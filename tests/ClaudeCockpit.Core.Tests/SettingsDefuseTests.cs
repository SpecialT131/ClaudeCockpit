// SettingsDefuseTests.cs – Entschärfen der Sitzungsdatei: nur die Cockpit-Hooks fallen weg, alles andere bleibt
// Zweck: SettingsDefuse.Strip und MentionsCockpit. Die
//        Sitzungsdatei entsteht wie im Cockpit über SettingsMerge.Plan mit den Cockpit-Hooks aus T.CockpitSettings
//        (18 Hooks: 16 HTTP-Hooks und die curl.exe-Hooks SessionStart und InstructionsLoaded). eine statusLine des Cockpits bleibt stehen. mit TasksTools 19 Hooks, die
//        vierte PostToolUse-Gruppe fällt ebenso weg.
// Stand: 2026-12-21
using System.Text;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.Tests;

public sealed class SettingsDefuseTests
{
    private const string Wd = @"C:\x";

    /// <summary>Einstellungen eines Nutzers mit eigenen Hooks, die das Cockpit nie anfassen darf.</summary>
    private const string UserSettings = """
        {
          "skipWorkflowUsageWarning": true,
          "permissions": { "allow": ["Bash(git status)"], "deny": ["Read(./.env)"] },
          "hooks": {
            "PreToolUse": [
              { "matcher": "NieDa", "hooks": [ { "type": "command", "command": "C:\\eigen\\pre.exe", "args": ["--still"] } ] }
            ],
            "Stop": [
              { "hooks": [ { "type": "http", "url": "http://127.0.0.1:9/eigen", "headers": { "X-Eigen": "1" } } ] }
            ]
          }
        }
        """;

    private static SettingsFileRead NeverRead(string path) =>
        throw new InvalidOperationException($"readFile darf nicht aufgerufen werden: {path}");

    private static string SessionFileWithUser() =>
        SettingsMerge.Plan(["--settings", UserSettings, "--continue"], T.CockpitSettings(), Wd, NeverRead).SettingsJson!;

    private static string SessionFileWithoutUser() =>
        SettingsMerge.Plan(["--continue"], T.CockpitSettings(), Wd, NeverRead).SettingsJson!;

    private static JsonObject Parse(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void Strip_entfernt_nur_Cockpit_Hooks()
    {
        var merged = SessionFileWithUser();
        Assert.Contains(HookServer.TokenHeader, merged, StringComparison.Ordinal);   // Voraussetzung: Cockpit-Hooks drin

        var result = SettingsDefuse.Strip(merged);

        Assert.NotNull(result);
        Assert.Equal(18, result.Removed);
        Assert.Equal(HookSettingsBuilder.HttpEvents.Count + HookSettingsBuilder.CurlEvents.Count, result.Removed);
        Assert.DoesNotContain(HookServer.TokenHeader, result.Json, StringComparison.OrdinalIgnoreCase);
        // Nutzer-Hooks und Schlüssel unverändert; Ereignisse nur mit Cockpit-Gruppen (SessionStart, PostToolUse …) weg.
        var stripped = Parse(result.Json);
        Assert.True(JsonNode.DeepEquals(Parse(UserSettings), stripped), result.Json);
        Assert.Equal(["PreToolUse", "Stop"], ((JsonObject)stripped["hooks"]!).Select(p => p.Key));
        Assert.False(SettingsDefuse.MentionsCockpit(result.Json));
    }

    [Fact]
    public void Strip_ohne_Nutzer_ergibt_leeres_Objekt()
    {
        var result = SettingsDefuse.Strip(SessionFileWithoutUser());

        Assert.NotNull(result);
        Assert.Equal(18, result.Removed);
        Assert.Equal("{}", result.Json);
    }

    [Fact]   // die vierte PostToolUse-Gruppe trägt dieselbe Kopfzeile und fällt mit weg
    public void Strip_entfernt_auch_die_vierte_Gruppe()
    {
        var cockpit = HookSettingsBuilder.Build(new HookSettingsOptions
        {
            BaseUrl = "http://127.0.0.1:5000", Token = "t", CurlPath = @"C:\Windows\System32\curl.exe", TasksTools = true,
        });
        (string[] Args, string? Expected)[] cases = [(["--continue"], "{}"), (["--settings", UserSettings, "--continue"], null)];
        foreach (var (args, expected) in cases)
        {
            var json = SettingsMerge.Plan(args, cockpit, Wd, NeverRead).SettingsJson!;
            Assert.Contains(ClaudeCockpit.Core.Mcp.McpProtocol.HookMatcher, json, StringComparison.Ordinal);   // Voraussetzung

            var result = SettingsDefuse.Strip(json);

            Assert.NotNull(result);
            Assert.Equal(19, result.Removed);
            Assert.DoesNotContain("mcp__cockpit-aufgaben__", result.Json, StringComparison.Ordinal);
            Assert.False(SettingsDefuse.MentionsCockpit(result.Json));
            if (expected is not null) Assert.Equal(expected, result.Json);
            else Assert.True(JsonNode.DeepEquals(Parse(UserSettings), Parse(result.Json)), result.Json);
        }
    }


    private static JsonObject CommandGroup(string command, string? matcher = null)
    {
        var g = new JsonObject();
        if (matcher is not null) g["matcher"] = matcher;
        g["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = command, ["args"] = new JsonArray(@"C:\S\routine.json") });
        return g;
    }

    private static string HandoverFile(params (string Evt, JsonObject Group)[] groups)
    {
        var hooks = new JsonObject();
        foreach (var (evt, group) in groups)
        {
            if (hooks[evt] is not JsonArray a) hooks[evt] = a = new JsonArray();
            a.Add(group.DeepClone());
        }
        return new JsonObject { ["hooks"] = hooks }.ToJsonString();
    }

    [Fact]
    public void Strip_entfernt_Routine_Gruppen_und_behält_Nutzer_Hooks()
    {
        var json = HandoverFile(
            ("SessionStart", CommandGroup(@"C:\X\COCKPIT-HANDOVER.EXE", "startup|clear|compact")),
            ("UserPromptSubmit", CommandGroup(@"C:\X\COCKPIT-HANDOVER.EXE")),
            ("PostToolUse", CommandGroup(@"C:\tools\my-hook.exe")),
            ("PostToolUse", CommandGroup("\"C:\\X\\cockpit-handover.exe\"")));

        var result = SettingsDefuse.Strip(json);

        Assert.NotNull(result);
        Assert.Equal(3, result.Removed);
        var hooks = (JsonObject)Parse(result.Json)["hooks"]!;
        Assert.Equal(["PostToolUse"], hooks.Select(p => p.Key));   // Ereignisse nur mit Programmgruppe verschwinden
        var left = Assert.Single((JsonArray)hooks["PostToolUse"]!)!;
        Assert.Equal(@"C:\tools\my-hook.exe", left["hooks"]![0]!["command"]!.GetValue<string>());
    }

    [Fact]
    public void Strip_erkennt_nur_den_genauen_Dateinamen()
    {
        var json = HandoverFile(
            ("PostToolUse", CommandGroup(@"C:\tools\my-cockpit-handover.exe")),
            ("PostToolUse", CommandGroup(@"C:\tools\cockpit-handover.exe.bak")));

        var result = SettingsDefuse.Strip(json);

        Assert.NotNull(result);
        Assert.Equal(0, result.Removed);
        Assert.Equal(2, ((JsonArray)Parse(result.Json)["hooks"]!["PostToolUse"]!).Count);
    }

    [Fact]
    public void Strip_ist_idempotent_mit_Programmgruppen()
    {
        var cockpit = HookSettingsBuilder.Build(new HookSettingsOptions
        {
            BaseUrl = "http://127.0.0.1:5000", Token = "t", CurlPath = @"C:\Windows\System32\curl.exe",
            Handover = new HandoverHook(@"C:\Cockpit\cockpit-handover.exe", @"C:\S\0f\routine.json"),
        });
        var json = SettingsMerge.Plan(["--settings", UserSettings], cockpit, Wd, NeverRead).SettingsJson!;
        var first = SettingsDefuse.Strip(json);
        Assert.NotNull(first);
        Assert.Equal(HookSettingsBuilder.HttpEvents.Count + HookSettingsBuilder.CurlEvents.Count + 3, first.Removed);
        Assert.DoesNotContain("cockpit-handover", first.Json, StringComparison.OrdinalIgnoreCase);
        Assert.True(JsonNode.DeepEquals(Parse(UserSettings), Parse(first.Json)), first.Json);
        var second = SettingsDefuse.Strip(first.Json);
        Assert.NotNull(second);
        Assert.Equal(0, second.Removed);
        Assert.Equal(first.Json, second.Json);
    }

    [Fact]   // die Statuszeile des Cockpits bleibt beim Entschärfen
    public void Strip_laesst_Cockpit_statusLine_stehen()
    {
        const string command = "C:/cockpit/cockpit-statusline.exe C:/sessions/0f/statusline.json";
        var cockpit = HookSettingsBuilder.Build(new HookSettingsOptions
        {
            BaseUrl = "http://127.0.0.1:5000", Token = "t", CurlPath = @"C:\Windows\System32\curl.exe", StatusLineCommand = command,
        });
        var user = """{ "statusLine": { "type": "command", "command": "nutzer.sh", "padding": 2 } }""";
        foreach (var args in new[] { new[] { "--continue" }, new[] { "--settings", user } })
        {
            var json = SettingsMerge.Plan(args, cockpit, Wd, NeverRead).SettingsJson!;
            var result = SettingsDefuse.Strip(json);
            Assert.NotNull(result);
            Assert.Equal(18, result.Removed);
            var line = Parse(result.Json)["statusLine"]!.AsObject();
            Assert.Equal(command, (string?)line["command"]);   // Hintergrund-Sitzungen rufen den Weiterleiter weiter auf
            Assert.Equal("command", (string?)line["type"]);
            Assert.False(SettingsDefuse.MentionsCockpit(result.Json));   // das Aufräumen fasst die Datei danach nicht mehr an
        }
    }

    [Fact]
    public void Strip_ist_idempotent()
    {
        var first = SettingsDefuse.Strip(SessionFileWithUser())!;

        var second = SettingsDefuse.Strip(first.Json);

        Assert.NotNull(second);
        Assert.Equal(0, second.Removed);
        Assert.Equal(first.Json, second.Json);
    }

    [Theory]
    [InlineData("kein json")]
    [InlineData("[1]")]
    [InlineData("\"X-Cockpit-Token\"")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("{\"hooks\": {\"Stop\": [")]   // abgeschnitten
    public void Strip_laesst_kaputtes_JSON_unberuehrt(string text)
    {
        Assert.Null(SettingsDefuse.Strip(text));
    }

    [Fact]
    public void Strip_laesst_Text_ueber_2_MiB_unberuehrt()
    {
        // Ein gültiges Objekt mit einem Cockpit-Hook, aufgefüllt auf genau die Grenze bzw. ein Byte darüber.
        const string head = "{\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"http\",\"headers\":{\"X-Cockpit-Token\":\"t\"}}]}]},\"pad\":\"";
        const string tail = "\"}";
        var fill = SettingsMerge.MaxSettingsFileBytes - Encoding.UTF8.GetByteCount(head + tail);
        var atLimit = head + new string('x', fill) + tail;
        var overLimit = head + new string('x', fill + 1) + tail;
        // Mehrbyte-Zeichen zählen nach UTF-8, nicht nach UTF-16-Zeichen (weniger Zeichen als die Grenze, mehr Bytes).
        var umlauts = head + new string('ä', fill / 2 + 1) + tail;
        Assert.Equal(SettingsMerge.MaxSettingsFileBytes, Encoding.UTF8.GetByteCount(atLimit));
        Assert.True(umlauts.Length < SettingsMerge.MaxSettingsFileBytes);

        Assert.Equal(1, SettingsDefuse.Strip(atLimit)?.Removed);
        Assert.Null(SettingsDefuse.Strip(overLimit));
        Assert.Null(SettingsDefuse.Strip(umlauts));
    }

    [Fact]
    public void Strip_erkennt_http_und_curl()
    {
        const string json = """
            {
              "hooks": {
                "Stop": [
                  { "hooks": [ { "type": "http", "url": "http://127.0.0.1:1/hook/Stop", "headers": { "x-cockpit-token": "t" } } ] }
                ],
                "SessionStart": [
                  { "hooks": [
                      { "type": "command", "command": "C:\\Windows\\System32\\curl.exe",
                        "args": ["-s", "-H", "X-Cockpit-Token: t", "--data-binary", "@-", "http://127.0.0.1:1/hook/SessionStart"] },
                      { "type": "command", "command": "C:\\eigen\\start.exe", "args": ["-H", "X-Anderes: t"] }
                  ] }
                ]
              }
            }
            """;

        var result = SettingsDefuse.Strip(json);

        Assert.NotNull(result);
        Assert.Equal(2, result.Removed);
        var expected = JsonNode.Parse("""
            { "hooks": { "SessionStart": [ { "hooks": [
                { "type": "command", "command": "C:\\eigen\\start.exe", "args": ["-H", "X-Anderes: t"] } ] } ] } }
            """);
        Assert.True(JsonNode.DeepEquals(expected, Parse(result.Json)), result.Json);
    }

    [Fact]
    public void Strip_behaelt_gemischte_Gruppe()
    {
        const string json = """
            {
              "hooks": {
                "PostToolUse": [
                  { "matcher": "Edit|Write", "hooks": [
                      { "type": "command", "command": "C:\\eigen\\fmt.exe" },
                      { "type": "http", "url": "http://127.0.0.1:1/hook/PostToolUse", "headers": { "X-Cockpit-Token": "t" } }
                  ] }
                ]
              }
            }
            """;

        var result = SettingsDefuse.Strip(json);

        Assert.NotNull(result);
        Assert.Equal(1, result.Removed);
        var expected = JsonNode.Parse("""
            { "hooks": { "PostToolUse": [ { "matcher": "Edit|Write", "hooks": [
                { "type": "command", "command": "C:\\eigen\\fmt.exe" } ] } ] } }
            """);
        Assert.True(JsonNode.DeepEquals(expected, Parse(result.Json)), result.Json);
    }

    [Fact]
    public void Strip_laesst_leere_Teile_des_Nutzers_stehen()
    {
        // Leer war es schon vorher: Das Cockpit räumt nur auf, was durch sein Entfernen leer wurde.
        const string json = """{ "hooks": { "Stop": [ { "hooks": [] } ], "Notification": [] }, "env": {} }""";

        var result = SettingsDefuse.Strip(json);

        Assert.NotNull(result);
        Assert.Equal(0, result.Removed);
        Assert.Equal(json, result.Json);   // nichts entfernt: Text unverändert
        Assert.Equal(0, SettingsDefuse.Strip("""{ "hooks": {} }""")!.Removed);
        Assert.Equal(0, SettingsDefuse.Strip("""{ "hooks": "nein", "model": "opus" }""")!.Removed);
    }

    [Theory]
    [InlineData("""{"headers":{"X-Cockpit-Token":"t"}}""", true)]
    [InlineData("""{"headers":{"x-cockpit-TOKEN":"t"}}""", true)]
    [InlineData("""["-H","X-Cockpit-Token: t"]""", true)]
    [InlineData("""{"headers":{"X-Cockpit-Job":"${CLAUDE_JOB_DIR}"}}""", false)]
    [InlineData("", false)]
    public void MentionsCockpit_ohne_Gross_Kleinschreibung(string text, bool expected)
    {
        Assert.Equal(expected, SettingsDefuse.MentionsCockpit(text));
    }
}
