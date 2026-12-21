// SettingsMergeTests.cs
// Stand: 2026-12-21
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.Tests;

public sealed class SettingsMergeTests
{
    private const string Wd = @"C:\x";
    private const string P = @"D:\s\hooks.json";

    private static JsonObject Cockpit() => T.CockpitSettings();

    /// <summary>Für Fälle, in denen das Cockpit nichts lesen darf: Ein Aufruf ließe den Test scheitern.</summary>
    private static SettingsFileRead NeverRead(string path) =>
        throw new InvalidOperationException($"readFile darf nicht aufgerufen werden: {path}");

    private static void AssertUnchanged(SettingsPlan plan, string[] args)
    {
        Assert.Null(plan.SettingsJson);
        Assert.False(plan.HooksActive);
        Assert.NotNull(plan.Warning);
        Assert.Equal(args, plan.ArgsWith(P));
    }

    // --- Erkennen und Ersetzen der Angabe ---

    [Fact]
    public void Nur_die_letzte_Angabe_wird_ersetzt_ihre_Form_bleibt()
    {
        var read = new List<string>();
        string[] args = ["--settings", @"C:\a.json", "--continue", @"--settings=C:\Users\Max Muster\b.json", "-p", "Hallo & 100%"];
        var plan = SettingsMerge.Plan(args, Cockpit(), @"C:\x", p => { read.Add(p); return new(@"{""model"":""opus""}", null); });

        Assert.Equal([@"C:\Users\Max Muster\b.json"], read);
        Assert.True(plan.HooksActive);
        Assert.Null(plan.Warning);
        Assert.Equal(["--settings", @"C:\a.json", "--continue", @"--settings=D:\s\hooks.json", "-p", "Hallo & 100%"],
                     plan.ArgsWith(@"D:\s\hooks.json"));
        Assert.Equal("opus", (string?)JsonNode.Parse(plan.SettingsJson!)!["model"]);
    }

    [Fact]
    public void Ohne_settings_wird_die_Sitzungsdatei_vorangestellt()
    {
        var plan = SettingsMerge.Plan(["--continue"], Cockpit(), Wd, NeverRead);

        Assert.True(JsonNode.DeepEquals(Cockpit(), JsonNode.Parse(plan.SettingsJson!)));
        Assert.True(plan.HooksActive);
        Assert.Null(plan.Warning);
        Assert.Equal(["--settings", P, "--continue"], plan.ArgsWith(P));
    }

    [Fact]
    public void Pfad_mit_Leerzeichen_als_zwei_Argumente()
    {
        var read = new List<string>();
        var plan = SettingsMerge.Plan(["--settings", @"C:\Users\Max Muster\meine settings.json", "-p", "x"], Cockpit(), Wd,
                                      p => { read.Add(p); return new("{}", null); });

        Assert.Equal([@"C:\Users\Max Muster\meine settings.json"], read);
        Assert.Equal(["--settings", P, "-p", "x"], plan.ArgsWith(P));
    }

    [Theory]
    [InlineData(@"conf\s.json", @"F:\Meine Projekte\Mein Projekt\conf\s.json")]
    [InlineData(@"..\s.json", @"F:\Meine Projekte\s.json")]
    public void Relativer_Pfad_gilt_vom_Arbeitsordner(string value, string expected)
    {
        var read = new List<string>();
        var plan = SettingsMerge.Plan(["--settings", value], Cockpit(), @"F:\Meine Projekte\Mein Projekt",
                                      p => { read.Add(p); return new("{}", null); });

        Assert.Equal([expected], read);
        Assert.True(plan.HooksActive);
        Assert.Equal(["--settings", P], plan.ArgsWith(P));
    }

    [Fact]
    public void JSON_Text_wird_zusammengeführt()
    {
        var spaced = SettingsMerge.Plan(["--settings", "  {\"env\":{\"A\":\"1\"}}"], Cockpit(), Wd, NeverRead);
        var spacedJson = JsonNode.Parse(spaced.SettingsJson!)!;
        Assert.Equal("1", (string?)spacedJson["env"]!["A"]);
        Assert.NotNull(spacedJson["hooks"]!["Stop"]);
        Assert.Equal(["--settings", P], spaced.ArgsWith(P));

        var equals = SettingsMerge.Plan(["--settings={\"model\":\"x\"}"], Cockpit(), Wd, NeverRead);
        Assert.Equal("x", (string?)JsonNode.Parse(equals.SettingsJson!)!["model"]);
        Assert.Equal(["--settings=" + P], equals.ArgsWith(P));

        // Leerraum auch hinter der schließenden Klammer: Claude kürzt beide Enden (trim).
        var trailing = SettingsMerge.Plan(["--settings", " {\"model\":\"y\"}\n "], Cockpit(), Wd, NeverRead);
        Assert.Equal("y", (string?)JsonNode.Parse(trailing.SettingsJson!)!["model"]);
    }

    [Theory]
    [InlineData("{x}.json", @"C:\x\{x}.json")]
    [InlineData("{\"model\":\"x\"", @"C:\x\{""model"":""x""")]
    [InlineData(@"{conf}\s.json", @"C:\x\{conf}\s.json")]
    public void JSON_Text_nur_mit_Klammern_an_beiden_Enden(string value, string expected)
    {
        // Wie Claude 2.1.306: JSON-Text nur, wenn der Wert nach dem Kürzen des Leerraums mit „{“
        // beginnt und mit „}“ endet; sonst ist er ein Pfad, auch wenn er mit „{“ beginnt.
        var read = new List<string>();
        var plan = SettingsMerge.Plan(["--settings", value], Cockpit(), Wd, p => { read.Add(p); return new("{}", null); });

        Assert.Equal([expected], read);
        Assert.True(plan.HooksActive);
        Assert.Equal(["--settings", P], plan.ArgsWith(P));
    }

    [Fact]
    public void Angaben_nach_Doppelstrich_zählen_nicht()
    {
        var plan = SettingsMerge.Plan(["-p", "x", "--", "--settings", @"C:\a.json"], Cockpit(), Wd, NeverRead);

        Assert.True(plan.HooksActive);
        Assert.Equal(["--settings", P, "-p", "x", "--", "--settings", @"C:\a.json"], plan.ArgsWith(P));
    }

    [Fact]
    public void Andere_Schreibweise_ist_keine_Angabe()
    {
        // Claude vergleicht den Namen der Option genau; „--Settings“ ginge als Argument an Claude.
        var plan = SettingsMerge.Plan(["--Settings", @"C:\a.json"], Cockpit(), Wd, NeverRead);

        Assert.Equal(["--settings", P, "--Settings", @"C:\a.json"], plan.ArgsWith(P));
    }

    [Fact]
    public void Wert_ist_das_nächste_Argument_auch_mit_Bindestrich()
    {
        var read = new List<string>();
        Func<string, SettingsFileRead> reader = p => { read.Add(p); return new("{}", null); };

        var dash = SettingsMerge.Plan(["--settings", "-p", "--continue"], Cockpit(), Wd, reader);
        Assert.Equal(["--settings", P, "--continue"], dash.ArgsWith(P));

        // Das Wert-Argument wird beim Weitersuchen übersprungen: Das zweite „--settings“ ist der Wert des ersten.
        var twice = SettingsMerge.Plan(["--settings", "--settings", "s.json"], Cockpit(), Wd, reader);
        Assert.Equal(["--settings", P, "s.json"], twice.ArgsWith(P));

        Assert.Equal([@"C:\x\-p", @"C:\x\--settings"], read);
    }

    // --- --mcp-config unmittelbar vor dem --settings des Cockpits ---
    // Claudes --mcp-config nimmt mehrere Werte (variadisch): Es verschluckt alles bis zur nächsten Option. Deshalb folgt
    // dem Pfad von mcp.json immer das --settings des Cockpits, und alle Nutzer-Argumente bleiben in ihrer Reihenfolge.

    private const string M = @"D:\s\mcp.json";

    private static SettingsFileRead ReadEmpty(string path) => new("{}", null);

    [Fact]
    public void Ohne_Nutzer_settings_steht_mcp_config_vor_settings_vorn()
    {
        string[] args = ["--continue", "Auftrag mit Leerzeichen"];
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, NeverRead);

        Assert.Equal(["--mcp-config", M, "--settings", P, "--continue", "Auftrag mit Leerzeichen"], plan.ArgsWith(P, M));
        Assert.Equal(["--mcp-config", M, "--settings", P], SettingsMerge.Plan([], Cockpit(), Wd, NeverRead).ArgsWith(P, M));
    }

    [Fact]
    public void Mit_Nutzer_settings_davor_eingefuegt()
    {
        string[] args = ["--model", "haiku", "--settings", "u.json", "Auftrag mit Leerzeichen"];
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, ReadEmpty);

        Assert.Equal(["--model", "haiku", "--mcp-config", M, "--settings", P, "Auftrag mit Leerzeichen"], plan.ArgsWith(P, M));
    }

    [Fact]
    public void Gleichheitsform()
    {
        string[] args = ["--settings=u.json", "x y"];
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, ReadEmpty);

        Assert.Equal(["--mcp-config", M, "--settings=" + P, "x y"], plan.ArgsWith(P, M));
    }

    [Fact]
    public void Mit_eigenem_mcp_config_des_Nutzers()
    {
        string[] args = ["--mcp-config", "u.json", "--settings", "x", "Auftrag"];
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, ReadEmpty);

        // X1: zwei --mcp-config hintereinander laden beide Server.
        Assert.Equal(["--mcp-config", "u.json", "--mcp-config", M, "--settings", P, "Auftrag"], plan.ArgsWith(P, M));
    }

    /// <summary>Fälle für die zwei Eigenschaften der Einfügestelle: ohne und mit Angabe des Nutzers, beide Formen, zwei
    /// Angaben, eigenes --mcp-config, „--“ davor und dahinter, Auftrag am Ende.</summary>
    public static TheoryData<string[]> McpCases() => new()
    {
        new[] { "--continue", "Auftrag mit Leerzeichen" },
        new[] { "--model", "haiku", "--settings", "u.json", "Auftrag mit Leerzeichen" },
        new[] { "--settings=u.json", "x y" },
        new[] { "--mcp-config", "u.json", "--settings", "x", "Auftrag" },
        new[] { "--mcp-config", "a.json", "b.json", "--settings=s.json", "--continue", "Auftrag" },
        new[] { "--settings", @"C:\a.json", "--continue", "--settings=b.json", "-p", "Hallo & 100%" },
        new[] { "--settings", "u.json", "-p", "--", "--settings", "x", "Auftrag" },
        new[] { "-p", "--", "--settings", "u.json", "Auftrag" },
        new[] { "--continue", "--settings=u.json", "--", "--mcp-config", "Auftrag" },
        new[] { "--", "--mcp-config", "x.json", "--settings" },
        new[] { "--settings", "-p", "Auftrag" },
        new[] { "--strict-mcp-config", "--settings", "u.json" },   // das Cockpit hängt so nie an (McpAttach); die Stelle stimmt trotzdem
    };

    /// <summary>Stelle des eingefügten Paars: das einzige „--mcp-config“, dem genau <see cref="M"/> folgt.</summary>
    private static int InsertedAt(IReadOnlyList<string> result)
    {
        var hits = Enumerable.Range(0, result.Count - 1).Where(i => result[i] == "--mcp-config" && result[i + 1] == M).ToList();
        return Assert.Single(hits);
    }

    [Theory]
    [MemberData(nameof(McpCases))]
    public void Auftrag_hinter_den_Optionen_bleibt_Auftrag(string[] args)
    {
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, ReadEmpty);
        Assert.NotNull(plan.SettingsJson);

        var result = plan.ArgsWith(P, M);

        // Dem Pfad von mcp.json folgt immer das --settings des Cockpits: getrennt mit der Sitzungsdatei, sonst in der =-Form.
        var at = InsertedAt(result);
        Assert.StartsWith("--settings", result[at + 2], StringComparison.Ordinal);
        if (result[at + 2] == "--settings")
            Assert.Equal(P, result[at + 3]);
        else
            Assert.Equal("--settings=" + P, result[at + 2]);
        // Zwischen dem Pfad und --settings steht kein Nutzer-Argument, das Claude als weiteren Wert des variadischen
        // Schalters läse; das letzte Argument (meist der Auftrag) bleibt am Ende, das Paar steht nie dahinter.
        Assert.Equal(plan.ArgsWith(P)[^1], result[^1]);
        Assert.Equal(plan.ArgsWith(P).Count + 2, result.Count);
    }

    [Theory]
    [MemberData(nameof(McpCases))]
    public void Nutzerargumente_sonst_unveraendert_und_in_Reihenfolge(string[] args)
    {
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, ReadEmpty);

        var result = plan.ArgsWith(P, M).ToList();
        var at = InsertedAt(result);
        result.RemoveRange(at, 2);

        // Ohne die zwei eingefügten Elemente genau die Argumente ohne mcp.json – Zeichen für Zeichen, in Reihenfolge.
        Assert.Equal(plan.ArgsWith(P), result);
        Assert.Equal(plan.ArgsWith(P), plan.ArgsWith(P, null));
    }

    public static TheoryData<string[]> WithoutSessionFileCases() => new()
    {
        new[] { "--continue", "--settings" },                                  // --settings ohne Wert
        new[] { "--settings", "{\"disableAllHooks\":true}", "Auftrag" },       // schaltet alle Hooks ab
        new[] { "--settings={\"hooks\":1}", "Auftrag" },                       // nicht zusammenführbar
    };

    [Theory]
    [MemberData(nameof(WithoutSessionFileCases))]
    public void Ohne_Sitzungsdatei_kein_mcp_config(string[] args)
    {
        // ohne --settings des Cockpits hätte „unmittelbar davor“ keinen Anker – dann gar kein --mcp-config.
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, NeverRead);
        Assert.Null(plan.SettingsJson);

        Assert.Equal(args, plan.ArgsWith(P, M));
    }

    [Fact]
    public void Pfad_von_mcp_json_leer_oder_nicht_vollstaendig_wirft()
    {
        var plan = SettingsMerge.Plan(["--continue"], Cockpit(), Wd, NeverRead);

        Assert.Throws<ArgumentException>(() => plan.ArgsWith(P, ""));
        Assert.Throws<ArgumentException>(() => plan.ArgsWith(P, "mcp.json"));       // relativ
        Assert.Throws<ArgumentException>(() => plan.ArgsWith(P, "-x"));             // sähe aus wie eine Option
        Assert.Throws<ArgumentException>(() => plan.ArgsWith(P, @"\s\mcp.json"));   // ohne Laufwerk
    }

    // --- Inhalt der Sitzungsdatei ---

    [Fact]
    public void Eigene_Hooks_für_dieselben_Ereignisse_bleiben_vorn()
    {
        const string user = """
            {"hooks":{
              "Stop":[{"hooks":[{"type":"command","command":"x"}]}],
              "PostToolUse":[{"matcher":"Bash","hooks":[{"type":"command","command":"y"}]}]
            }}
            """;
        var plan = SettingsMerge.Plan(["--settings", @"C:\u.json"], Cockpit(), Wd, _ => new(user, null));

        var result = JsonNode.Parse(plan.SettingsJson!)!["hooks"]!.AsObject();
        var original = JsonNode.Parse(user)!["hooks"]!;
        var cockpit = Cockpit()["hooks"]!.AsObject();

        var stop = result["Stop"]!.AsArray();
        Assert.Equal(2, stop.Count);
        Assert.True(JsonNode.DeepEquals(original["Stop"]![0], stop[0]));
        Assert.True(JsonNode.DeepEquals(cockpit["Stop"]![0], stop[1]));

        var post = result["PostToolUse"]!.AsArray();
        Assert.Equal(4, post.Count);
        Assert.True(JsonNode.DeepEquals(original["PostToolUse"]![0], post[0]));
        Assert.Equal(["Bash", "Agent|Task|Workflow|SendMessage", "Edit|Write|NotebookEdit", "Artifact|ArtifactData|mcp__claude_ai_Claude_Docs__.*|mcp__claude-artifacts__.*"], post.Select(g => (string?)g!["matcher"]));
        Assert.True(JsonNode.DeepEquals(cockpit["PostToolUse"], new JsonArray(post[1]!.DeepClone(), post[2]!.DeepClone(), post[3]!.DeepClone())));

        foreach (var (evt, groups) in cockpit)
        {
            if (evt is "Stop" or "PostToolUse") continue;
            Assert.True(JsonNode.DeepEquals(groups, result[evt]), evt);
        }

        // Ereignisse des Nutzers an ihrer Stelle, neue in der Reihenfolge des Cockpits dahinter.
        var newEvents = cockpit.Select(p => p.Key).Where(k => k is not ("Stop" or "PostToolUse"));
        Assert.Equal(["Stop", "PostToolUse", .. newEvents], result.Select(p => p.Key));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Andere_Schlüssel_bleiben_unverändert(bool userHasHooks)
    {
        var hooks = userHasHooks ? "\"hooks\":{}," : "";
        var user = "{\"model\":\"opus\"," + hooks + "\"env\":{\"A\":\"1\"},\"permissions\":{\"allow\":[\"Bash(git:*)\"]}," +
                   "\"statusLine\":{\"type\":\"command\",\"command\":\"echo ä\"},\"zukunft\":{\"a\":[1,2.50]}}";
        var plan = SettingsMerge.Plan(["--settings", @"C:\u.json"], Cockpit(), Wd, _ => new(user, null));

        var result = JsonNode.Parse(plan.SettingsJson!)!.AsObject();
        var original = JsonNode.Parse(user)!.AsObject();
        foreach (var key in new[] { "model", "env", "permissions", "statusLine", "zukunft" })
            Assert.True(JsonNode.DeepEquals(original[key], result[key]), key);
        Assert.Contains("2.50", plan.SettingsJson);

        string[] order = userHasHooks
            ? ["model", "hooks", "env", "permissions", "statusLine", "zukunft"]
            : ["model", "env", "permissions", "statusLine", "zukunft", "hooks"];
        Assert.Equal(order, result.Select(p => p.Key));
    }

    [Fact]
    public void Kommentare_und_abschließende_Kommas()
    {
        var plan = SettingsMerge.Plan(["--settings", @"C:\u.json"], Cockpit(), Wd,
                                      _ => new("{ // Kommentar\n \"model\": \"opus\", /* x */ }", null));

        using var doc = JsonDocument.Parse(plan.SettingsJson!);
        Assert.Equal("opus", doc.RootElement.GetProperty("model").GetString());
    }

    [Fact]
    public void Plan_verändert_die_Cockpit_Einstellungen_nicht()
    {
        var cockpit = Cockpit();
        var before = cockpit.ToJsonString();
        Func<string, SettingsFileRead> reader = _ => new("{\"hooks\":{\"Stop\":[]}}", null);

        var first = SettingsMerge.Plan(["--settings", @"C:\u.json"], cockpit, Wd, reader);
        var second = SettingsMerge.Plan(["--settings", @"C:\u.json"], cockpit, Wd, reader);
        Assert.NotNull(first.SettingsJson);
        Assert.Equal(first.SettingsJson, second.SettingsJson);

        var plain1 = SettingsMerge.Plan(["--continue"], cockpit, Wd, NeverRead);
        var plain2 = SettingsMerge.Plan(["--continue"], cockpit, Wd, NeverRead);
        Assert.Equal(plain1.SettingsJson, plain2.SettingsJson);

        Assert.Equal(before, cockpit.ToJsonString());
    }

    // --- Ohne Zusammenführung ---

    [Fact]
    public void disableAllHooks_bleibt_wirksam()
    {
        string[] args = ["--settings", @"C:\u.json", "--continue"];
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, _ => new("{\"disableAllHooks\":true,\"hooks\":{}}", null));

        AssertUnchanged(plan, args);
        Assert.Contains("disableAllHooks", plan.Warning);
        Assert.Contains("ohne Agenten-Anzeige", plan.Warning);

        // Claude prüft streng auf JSON true; ein Text „true“ oder false schaltet nichts ab.
        Assert.True(SettingsMerge.Plan(args, Cockpit(), Wd, _ => new("{\"disableAllHooks\":\"true\"}", null)).HooksActive);
        Assert.True(SettingsMerge.Plan(args, Cockpit(), Wd, _ => new("{\"disableAllHooks\":false}", null)).HooksActive);
    }

    public static TheoryData<string[], string?, string> NotMergeable => new()
    {
        { ["--settings", @"C:\u.json", "--continue"], "[1,2]", "kein JSON-Objekt" },
        { ["--settings", @"C:\u.json", "--continue"], "42", "kein JSON-Objekt" },
        { ["--settings", @"C:\u.json", "--continue"], "kein json", "nicht lesbar" },
        { ["--settings", @"C:\u.json", "--continue"], "{\"hooks\":[]}", "„hooks“ ist kein Objekt" },
        { ["--settings", @"C:\u.json", "--continue"], "{\"hooks\":null}", "„hooks“ ist kein Objekt" },
        { ["--settings", @"C:\u.json", "--continue"], "{\"hooks\":{\"Stop\":{}}}", "„hooks.Stop“ ist keine Liste" },
        { ["--continue", "--settings"], null, "--settings ohne Wert" },
        { ["--settings="], null, "--settings ohne Wert" },
        { ["--settings", ""], null, "--settings ohne Wert" },
    };

    [Theory]
    [MemberData(nameof(NotMergeable))]
    public void Nicht_zusammenführbar_startet_unverändert_mit_Hinweis(string[] args, string? fileText, string reason)
    {
        Func<string, SettingsFileRead> reader = fileText is null ? NeverRead : _ => new(fileText, null);
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, reader);

        AssertUnchanged(plan, args);
        Assert.Contains("--settings", plan.Warning);
        Assert.Contains("ohne Cockpit-Hooks", plan.Warning);
        Assert.Contains(reason, plan.Warning);
    }

    [Theory]
    [InlineData(@"\\server\share\s.json")]
    [InlineData("//server/s.json")]
    [InlineData(@"\\?\C:\s.json")]
    [InlineData("C:s.json")]
    [InlineData(@"\s.json")] // wurzelrelativ (Laufwerk offen): nicht eindeutig, deshalb gesperrt
    public void Gesperrte_Pfade_werden_nicht_gelesen(string value)
    {
        string[] args = ["--settings", value];
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, NeverRead);

        AssertUnchanged(plan, args);
        Assert.Contains("nicht erlaubt", plan.Warning);
    }

    [Fact]
    public void Lesefehler_kommt_in_den_Hinweis()
    {
        string[] args = ["--settings", @"C:\a.json"];
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, _ => new(null, @"Datei fehlt: C:\a.json"));

        AssertUnchanged(plan, args);
        Assert.Contains(@"Datei fehlt: C:\a.json", plan.Warning);
    }

    [Fact]
    public void Ergebnis_über_2_MiB_startet_unverändert()
    {
        // Claude nimmt eine --settings-Datei nur bis 2 MiB an (Doku cli-reference). Eingerückt wird aus einer
        // knappen Datei unter der Grenze eine Sitzungsdatei darüber; mit ihr startete Claude nicht.
        var compact = "{\"a\":[" + string.Join(",", Enumerable.Repeat("0", 700_000)) + "]}";
        Assert.True(compact.Length < SettingsMerge.MaxSettingsFileBytes);
        string[] args = ["--settings", @"C:\u.json"];
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, _ => new(compact, null));

        AssertUnchanged(plan, args);
        Assert.Contains("2 MiB", plan.Warning);
    }

    public static TheoryData<string> BrokenTexts => new()
    {
        "{\"\\ud800\":1}",
        "{\"a\":1,\"a\":2}",
        string.Concat(Enumerable.Repeat("{\"a\":", 200)) + "1" + new string('}', 200),
        "{",
        "",
        "  \n ",
    };

    [Theory]
    [MemberData(nameof(BrokenTexts))]
    public void Plan_wirft_nie(string text)
    {
        var fromFile = SettingsMerge.Plan(["--settings", @"C:\a.json"], Cockpit(), Wd, _ => new(text, null));
        var fromArgument = SettingsMerge.Plan(["--settings", text], Cockpit(), Wd, _ => new("{}", null));

        foreach (var plan in new[] { fromFile, fromArgument })
        {
            if (plan.SettingsJson is null) Assert.NotNull(plan.Warning);
            else JsonDocument.Parse(plan.SettingsJson).Dispose();
        }
    }

    // --- statusLine ---

    private const string Forwarder = @"C:\Programme\cockpit-statusline.exe";

    private static JsonObject CockpitWithStatusLine() => HookSettingsBuilder.Build(new HookSettingsOptions
    {
        BaseUrl = "http://127.0.0.1:5000", Token = "t", CurlPath = @"C:\Windows\System32\curl.exe", StatusLineCommand = Forwarder,
    });

    [Fact]
    public void Plan_ersetzt_nur_command_der_Nutzer_statusLine()
    {
        const string user = "{\"statusLine\":{\"type\":\"command\",\"command\":\"x\",\"padding\":3,\"refreshInterval\":5}}";
        var plan = SettingsMerge.Plan(["--settings", user], CockpitWithStatusLine(), Wd, NeverRead);

        var sl = JsonNode.Parse(plan.SettingsJson!)!["statusLine"]!.AsObject();
        Assert.Equal(Forwarder, sl["command"]!.GetValue<string>());
        Assert.Equal("command", sl["type"]!.GetValue<string>());
        Assert.Equal(3, sl["padding"]!.GetValue<int>());
        Assert.Equal(5, sl["refreshInterval"]!.GetValue<int>());
        Assert.Equal(4, sl.Count);
    }

    [Fact]
    public void Plan_ohne_Nutzer_statusLine_uebernimmt_die_des_Cockpits()
    {
        var withUserFile = SettingsMerge.Plan(["--settings", "{\"model\":\"opus\"}"], CockpitWithStatusLine(), Wd, NeverRead);
        var alone = SettingsMerge.Plan(["--continue"], CockpitWithStatusLine(), Wd, NeverRead);

        foreach (var plan in new[] { withUserFile, alone })
        {
            var sl = JsonNode.Parse(plan.SettingsJson!)!["statusLine"]!.AsObject();
            Assert.Equal(["type", "command"], sl.Select(p => p.Key));
            Assert.Equal(Forwarder, sl["command"]!.GetValue<string>());
        }
    }

    [Fact]
    public void Plan_ohne_Cockpit_statusLine_laesst_die_des_Nutzers_unberuehrt()
    {
        const string user = "{\"statusLine\":{\"type\":\"command\",\"command\":\"x\",\"padding\":3}}";
        var plan = SettingsMerge.Plan(["--settings", user], Cockpit(), Wd, NeverRead);

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(user)!["statusLine"], JsonNode.Parse(plan.SettingsJson!)!["statusLine"]));
        Assert.False(JsonNode.Parse(SettingsMerge.Plan(["--continue"], Cockpit(), Wd, NeverRead).SettingsJson!)!.AsObject().ContainsKey("statusLine"));
    }

    [Fact]
    public void Plan_ersetzt_eine_statusLine_des_Nutzers_die_kein_Objekt_ist()
    {
        var plan = SettingsMerge.Plan(["--settings", "{\"statusLine\":\"x\"}"], CockpitWithStatusLine(), Wd, NeverRead);

        Assert.True(plan.HooksActive);
        Assert.Equal(Forwarder, JsonNode.Parse(plan.SettingsJson!)!["statusLine"]!["command"]!.GetValue<string>());
    }

    // --- ReadUserSettings ---

    [Fact]
    public void ReadUserSettings_liest_Datei_und_JSON_Text()
    {
        var fromText = SettingsMerge.ReadUserSettings(["-p", "--settings", "{\"a\":1}"], Wd, NeverRead);
        Assert.Equal(1, fromText!["a"]!.GetValue<int>());

        var read = new List<string>();
        var fromFile = SettingsMerge.ReadUserSettings(["--settings", @"C:\u1.json", "--settings=" + @"C:\u2.json"], Wd,
            p => { read.Add(p); return new("{\"b\":2, // Kommentar\n}", null); });
        Assert.Equal([@"C:\u2.json"], read);   // die letzte zählt
        Assert.Equal(2, fromFile!["b"]!.GetValue<int>());

        var relative = SettingsMerge.ReadUserSettings(["--settings", "s.json"], Wd, p => { read.Add(p); return new("{}", null); });
        Assert.NotNull(relative);
        Assert.Equal(Path.Combine(Wd, "s.json"), read[^1]);
    }

    [Fact]
    public void ReadUserSettings_gibt_null_wenn_nichts_lesbar_ist()
    {
        Assert.Null(SettingsMerge.ReadUserSettings([], Wd, NeverRead));
        Assert.Null(SettingsMerge.ReadUserSettings(["-p", "--", "--settings", "{}"], Wd, NeverRead));
        Assert.Null(SettingsMerge.ReadUserSettings(["--settings"], Wd, NeverRead));
        Assert.Null(SettingsMerge.ReadUserSettings(["--settings", "[1]"], Wd, _ => new("[1]", null)));
        Assert.Null(SettingsMerge.ReadUserSettings(["--settings", @"C:\a.json"], Wd, _ => new(null, "Datei fehlt")));
        Assert.Null(SettingsMerge.ReadUserSettings(["--settings", "{kaputt}"], Wd, NeverRead));
        Assert.Null(SettingsMerge.ReadUserSettings(["--settings", @"\\server\share\x.json"], Wd, NeverRead));   // gesperrter Pfad
    }

    public static TheoryData<string> BrokenUserTexts => new()
    {
        "{\"statusLine\":{\"type\":\"command\",\"command\":\"x\",\"command\":\"y\"}}",
        "{\"x\":[{\"k\":1,\"k\":2}]}",
        "{\"\ud800\":1}",
    };

    [Theory]
    [MemberData(nameof(BrokenUserTexts))]
    [MemberData(nameof(BrokenTexts))]
    public void ReadUserSettings_wirft_nie_und_liefert_nur_lesbare_Objekte(string text)
    {
        foreach (var obj in new[]
                 {
                     SettingsMerge.ReadUserSettings(["--settings", @"C:\a.json"], Wd, _ => new(text, null)),
                     SettingsMerge.ReadUserSettings(["--settings", text], Wd, _ => new(text, null)),
                 })
        {
            if (obj is null) continue;
            obj.ToJsonString();   // nie ein Objekt, das erst beim Zugriff wirft
            _ = obj["statusLine"];
        }
        // Die kaputten Fälle ergeben null (nicht lesbar).
        if (text.Contains("\"a\":1,\"a\"") || text.Contains("\"k\":1,\"k\"") || text.Contains("\"command\":\"y\""))   // ein einzelnes Surrogat liest .NET als U+FFFD (kein Fehler)
            Assert.Null(SettingsMerge.ReadUserSettings(["--settings", @"C:\a.json"], Wd, _ => new(text, null)));
    }

    // --- Leser für die Datei des Nutzers ---

    [Fact]
    public void ReadFile_fehlende_Datei()
    {
        using var dir = new TempDir();
        foreach (var path in new[] { dir.Combine("fehlt.json"), dir.Combine("kein-ordner", "s.json") })
        {
            var read = SettingsMerge.ReadFile(path);
            Assert.Null(read.Text);
            Assert.Contains("fehlt", read.Error);
        }
    }

    private static string WriteJsonOfSize(TempDir dir, string name, int bytes)
    {
        // {"a":"xxx…"} – 8 Zeichen Rahmen, alles ASCII: Zeichen = Byte.
        var path = dir.Combine(name);
        File.WriteAllText(path, "{\"a\":\"" + new string('x', bytes - 8) + "\"}", new UTF8Encoding(false));
        Assert.Equal(bytes, new FileInfo(path).Length);
        return path;
    }

    [Fact]
    public void ReadFile_nimmt_genau_2_MiB_an()
    {
        Assert.Equal(2_097_152, SettingsMerge.MaxSettingsFileBytes);
        using var dir = new TempDir();
        var read = SettingsMerge.ReadFile(WriteJsonOfSize(dir, "s.json", 2_097_152));

        Assert.Null(read.Error);
        Assert.Equal(2_097_152, read.Text!.Length);
    }

    [Fact]
    public void ReadFile_weist_mehr_als_2_MiB_ab()
    {
        using var dir = new TempDir();
        var read = SettingsMerge.ReadFile(WriteJsonOfSize(dir, "s.json", 2_097_153));

        Assert.Null(read.Text);
        Assert.Contains("2 MiB", read.Error);
    }

    [Fact]
    public void Datei_über_2_MiB_startet_unverändert()
    {
        using var dir = new TempDir();
        string[] args = ["--settings", WriteJsonOfSize(dir, "s.json", 2_097_153)];
        var plan = SettingsMerge.Plan(args, Cockpit(), Wd, SettingsMerge.ReadFile);

        AssertUnchanged(plan, args);
        Assert.Contains("2 MiB", plan.Warning);
    }

    [Fact]
    public void ReadFile_entfernt_die_BOM()
    {
        using var dir = new TempDir();
        const string text = "{\"model\":\"ä\"}";
        foreach (Encoding encoding in new Encoding[] { new UTF8Encoding(true), new UnicodeEncoding(false, true) })
        {
            var path = dir.Combine(encoding.WebName + ".json");
            File.WriteAllText(path, text, encoding);
            Assert.True(new FileInfo(path).Length > Encoding.UTF8.GetByteCount(text), "Datei ohne BOM geschrieben");

            Assert.Equal(text, SettingsMerge.ReadFile(path).Text);
        }
    }

    [Fact]
    public void ReadFile_Ordner_statt_Datei()
    {
        using var dir = new TempDir();
        var read = SettingsMerge.ReadFile(dir.Root);

        Assert.Null(read.Text);
        Assert.NotNull(read.Error);
    }

    [Fact]
    public void ReadFile_liest_eine_Datei_die_gerade_geschrieben_wird()
    {
        using var dir = new TempDir();
        var path = dir.Combine("s.json");
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        writer.Write(Encoding.UTF8.GetBytes("{\"model\":\"opus\"}"));
        writer.Flush();

        var read = SettingsMerge.ReadFile(path);
        Assert.Null(read.Error);
        Assert.Equal("{\"model\":\"opus\"}", read.Text);
    }

    // --- viewMode des Nutzers gewinnt immer ---

    private static JsonObject CockpitFocus() => HookSettingsBuilder.Build(new HookSettingsOptions
    {
        BaseUrl = "http://127.0.0.1:5000", Token = "t", FocusView = true,
    });

    private static string? ViewModeOf(SettingsPlan plan) =>
        JsonNode.Parse(plan.SettingsJson!)!.AsObject()["viewMode"]?.GetValue<string>();

    [Fact]
    public void viewMode_des_Nutzers_gewinnt_auch_default()
    {
        var plan = SettingsMerge.Plan(["--settings", """{"viewMode":"default"}"""], CockpitFocus(), Wd, NeverRead);
        Assert.Equal("default", ViewModeOf(plan));
    }

    [Fact]
    public void Ohne_viewMode_des_Nutzers_kommt_focus_mit_FocusView()
    {
        var plan = SettingsMerge.Plan(["--settings", """{"model":"opus"}"""], CockpitFocus(), Wd, NeverRead);
        Assert.Equal("focus", ViewModeOf(plan));
        Assert.Equal("focus", ViewModeOf(SettingsMerge.Plan([], CockpitFocus(), Wd, NeverRead)));
    }

    [Fact]
    public void Ohne_FocusView_kommt_kein_viewMode_und_der_des_Nutzers_bleibt()
    {
        var none = SettingsMerge.Plan(["--settings", """{"model":"opus"}"""], Cockpit(), Wd, NeverRead);
        Assert.Null(ViewModeOf(none));
        Assert.False(JsonNode.Parse(none.SettingsJson!)!.AsObject().ContainsKey("viewMode"));
        var kept = SettingsMerge.Plan(["--settings", """{"viewMode":"verbose"}"""], Cockpit(), Wd, NeverRead);
        Assert.Equal("verbose", ViewModeOf(kept));
    }

    // --- Gruppen der Übergabe-Routine neben Hooks des Nutzers ---

    [Fact]
    public void Routine_Gruppen_mit_Nutzer_settings_zusammengeführt()
    {
        var cockpit = HookSettingsBuilder.Build(new HookSettingsOptions
        {
            BaseUrl = "http://127.0.0.1:5000", Token = "t", CurlPath = @"C:\Windows\System32\curl.exe",
            Handover = new HandoverHook(@"C:\Cockpit\cockpit-handover.exe", @"C:\S\0f\routine.json"),
        });
        const string userHook = """{ "type": "command", "command": "C:\\tools\\my-hook.exe", "args": ["--x"] }""";
        var user = "{\"hooks\":{\"PostToolUse\":[{\"matcher\":\"Bash\",\"hooks\":[" + userHook + "]}]}}";
        var plan = SettingsMerge.Plan(["--settings", user], cockpit, Wd, NeverRead);
        var groups = (JsonArray)JsonNode.Parse(plan.SettingsJson!)!["hooks"]!["PostToolUse"]!;
        var text = groups.ToJsonString();
        Assert.Contains("cockpit-handover.exe", text, StringComparison.Ordinal);
        var mine = groups.Single(g => g!["hooks"]![0]!["command"]?.GetValue<string>() == @"C:\tools\my-hook.exe")!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("{\"matcher\":\"Bash\",\"hooks\":[" + userHook + "]}"), mine));
    }

    // --- „Neu starten“ plant die Sitzungsdatei mit dem neuen Schalter neu ---

    private static SettingsPlan PlanFocus(IReadOnlyList<string> args, bool focus) =>
        SettingsMerge.Plan(args, HookSettingsBuilder.Build(RestartOptions with { FocusView = focus }), Wd, NeverRead);

    private static readonly HookSettingsOptions RestartOptions = new() { BaseUrl = "http://127.0.0.1:5000", Token = "t" };

    [Fact]
    public void Neuplanung_mit_anderem_FocusView_weicht_nur_im_Schluessel_viewMode_ab()
    {
        var off = PlanFocus([], false).SettingsJson!;
        var on = PlanFocus([], true).SettingsJson!;
        Assert.NotEqual(off, on);
        var offObj = JsonNode.Parse(off)!.AsObject();
        var onObj = JsonNode.Parse(on)!.AsObject();
        Assert.False(offObj.ContainsKey("viewMode"));
        Assert.Equal("focus", onObj["viewMode"]!.GetValue<string>());
        onObj.Remove("viewMode");
        Assert.Equal(offObj.ToJsonString(), onObj.ToJsonString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Neuplanung_viewMode_des_Nutzers_gewinnt_und_der_Text_bleibt_gleich(bool focus)
    {
        string[] args = ["--settings", """{"viewMode":"verbose"}"""];
        var plan = PlanFocus(args, focus);
        Assert.Equal("verbose", ViewModeOf(plan));
        Assert.Equal(PlanFocus(args, !focus).SettingsJson, plan.SettingsJson);   // gleicher Text: nichts zu ersetzen
    }
}
