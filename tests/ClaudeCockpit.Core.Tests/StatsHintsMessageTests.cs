// StatsHintsMessageTests.cs – Nachrichten der Hinweise in der Statistik
// Zweck: Host → Seite central-stats-hints gegen die vereinbarte Form (Feldnamen, Reihenfolge, null-Formen, days, p = −1, Regeln und
//        Modelle aus den Tabellen des Kerns); Seite → Host central-stats-hint streng gelesen (n, action, 1–500 Einträge, Schlüssel
//        1–4096 Zeichen, Stufe), nur die Zentrale nimmt sie an.
// Stand: 2026-12-01
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsHintsMessageTests
{
    private static readonly DateOnly Recent = new(2026, 10, 22);
    private static readonly DateOnly Day = new(2026, 11, 30);

    private static HintsOut Out(DateTimeOffset? checkedAt = null, bool failed = false, string list = "ok", long ack = 0,
        IReadOnlyList<HintProject>? projects = null, IReadOnlyList<HintItem>? items = null, IReadOnlyList<HintSeenOut>? seen = null,
        bool firstPass = false) =>
        new(checkedAt, failed, list, ack, Recent, projects ?? [], items ?? [], seen ?? [], firstPass);

    private static string[] Names(JsonElement e) => [.. e.EnumerateObject().Select(p => p.Name)];

    private static WebMessage? P(string json) => WebMessageParser.Parse(json);

    // ---- central-stats-hints

    /// <summary>Das Beispiel für die Seite: zwei Projekte, vier Meldungen, drei gesehene Einträge.</summary>
    private static HintsOut Example() => Out(
        DateTimeOffset.FromUnixTimeMilliseconds(1796060400000), ack: 1796060300001,
        projects: [new("F--A", @"F:\A"), new("F--B", null)],
        items:
        [
            new("F--A\u001fhook\u001fSessionStart\u001fstart.ps1", "F--A", "H2", "warn", "hook", "SessionStart\u001fstart.ps1", null, null, Day,
                [new(null, 61), new(Day, 3)], null, null, null, null, null, null, false, null, 0, null),
            new("F--A\u001finstr\u001fF:\\A\\CLAUDE.MD", "F--A", "H4", "warn", "instr", @"F:\A\CLAUDE.md", "CLAUDE.md", null, Day, null,
                212000, null, 200000, null, "big", "Opus 4.6", true, null, 0, new("H7", 1432, true)),
            new("F--B\u001fskill-list\u001f", "F--B", "H6", "info", "skill-list", "", null, null, Day, null, 12, 41, null, null, null, null,
                false, ["a", "b"], 10, null),
            new("\u001fskill-file\u001fC:\\U\\.CLAUDE\\SKILLS\\X\\SKILL.MD", "", "H8", "info", "skill-file", @"C:\U\.claude\skills\x\SKILL.md", "x",
                @"C:\U\.claude\skills\x", Day, null, 620, null, null, null, null, null, false, null, 0, null),
        ],
        seen:
        [
            new(new("k1", "F--A", @"F:\A", "instr", @"F:\A\docs\x.md", "x.md", "H7", "info", new(2026, 11, 12)), 0, false),
            new(new("k2", "F--Weg", @"F:\Weg", "read", @"F:\Weg\y.md", null, "H9", "info", new(2026, 11, 1)), -1, true),
            new(new("k3", "", null, "skill-file", "z", "z", "H8", "info", new(2026, 10, 31)), -1, false),
        ]);

    [Fact]
    public void Form_Felder_und_Reihenfolge()
    {
        using var doc = JsonDocument.Parse(HostMessages.CentralStatsHints(Example()));
        var root = doc.RootElement;
        Assert.Equal(["type", "checkedAt", "failed", "list", "ack", "recentFrom", "rules", "models", "projects", "items", "seen", "firstPass"], Names(root));
        Assert.Equal("central-stats-hints", root.GetProperty("type").GetString());
        Assert.Equal(1796060400000, root.GetProperty("checkedAt").GetInt64());
        Assert.False(root.GetProperty("failed").GetBoolean());
        Assert.Equal("ok", root.GetProperty("list").GetString());
        Assert.Equal(1796060300001, root.GetProperty("ack").GetInt64());
        Assert.Equal("2026-10-22", root.GetProperty("recentFrom").GetString());
        Assert.False(root.GetProperty("firstPass").GetBoolean());
        Assert.Equal("""[{"dir":"F--A","cwd":"F:\\A"},{"dir":"F--B","cwd":null}]""", root.GetProperty("projects").GetRawText());
    }

    [Fact]
    public void Meldungen_mit_null_Formen_Tagen_und_Stelle_des_Projekts()
    {
        using var doc = JsonDocument.Parse(HostMessages.CentralStatsHints(Example()));
        var items = doc.RootElement.GetProperty("items");
        Assert.Equal(4, items.GetArrayLength());
        foreach (var i in items.EnumerateArray())
            Assert.Equal(["key", "p", "rule", "level", "subject", "name", "folder", "at", "days", "n", "m", "g", "unit", "window", "model", "disk",
                          "names", "more", "also"], Names(i));
        Assert.Equal([0, 0, 1, -1], items.EnumerateArray().Select(i => i.GetProperty("p").GetInt32()));

        var hook = items[0];
        Assert.Equal("F--A\u001fhook\u001fSessionStart\u001fstart.ps1", hook.GetProperty("key").GetString());
        Assert.Equal(("H2", "warn", "SessionStart\u001fstart.ps1", "2026-11-30"), (hook.GetProperty("rule").GetString(),
            hook.GetProperty("level").GetString(), hook.GetProperty("subject").GetString(), hook.GetProperty("at").GetString()));
        Assert.Equal("""[[null,61],["2026-11-30",3]]""", hook.GetProperty("days").GetRawText());
        foreach (var name in new[] { "name", "folder", "n", "m", "g", "unit", "window", "model", "also" })
            Assert.Equal(JsonValueKind.Null, hook.GetProperty(name).ValueKind);
        Assert.False(hook.GetProperty("disk").GetBoolean());
        Assert.Equal("[]", hook.GetProperty("names").GetRawText());   // nie null
        Assert.Equal(0, hook.GetProperty("more").GetInt32());

        var instr = items[1];
        Assert.Equal(JsonValueKind.Null, instr.GetProperty("days").ValueKind);
        Assert.Equal((212000L, 200000L, "big", "Opus 4.6", true), (instr.GetProperty("n").GetInt64(), instr.GetProperty("g").GetInt64(),
            instr.GetProperty("window").GetString(), instr.GetProperty("model").GetString(), instr.GetProperty("disk").GetBoolean()));
        Assert.Equal("""{"rule":"H7","n":1432,"disk":true}""", instr.GetProperty("also").GetRawText());

        var list = items[2];
        Assert.Equal((12L, 41L, """["a","b"]""", 10), (list.GetProperty("n").GetInt64(), list.GetProperty("m").GetInt64(),
            list.GetProperty("names").GetRawText(), list.GetProperty("more").GetInt32()));
        Assert.Equal(@"C:\U\.claude\skills\x", items[3].GetProperty("folder").GetString());
    }

    [Fact]
    public void Gesehene_Eintraege_ohne_Thema()
    {
        using var doc = JsonDocument.Parse(HostMessages.CentralStatsHints(Example()));
        var seen = doc.RootElement.GetProperty("seen");
        foreach (var s in seen.EnumerateArray())
            Assert.Equal(["key", "p", "dir", "cwd", "rule", "level", "subject", "name", "at", "gone"], Names(s));
        Assert.Equal("""{"key":"k1","p":0,"dir":"F--A","cwd":"F:\\A","rule":"H7","level":"info","subject":"F:\\A\\docs\\x.md","name":"x.md","at":"2026-11-12","gone":false}""",
            seen[0].GetRawText());
        Assert.Equal("""{"key":"k2","p":-1,"dir":"F--Weg","cwd":"F:\\Weg","rule":"H9","level":"info","subject":"F:\\Weg\\y.md","name":null,"at":"2026-11-01","gone":true}""",
            seen[1].GetRawText());
        Assert.Equal((-1, "", JsonValueKind.Null, false), (seen[2].GetProperty("p").GetInt32(), seen[2].GetProperty("dir").GetString(),
            seen[2].GetProperty("cwd").ValueKind, seen[2].GetProperty("gone").GetBoolean()));
    }

    [Fact]
    public void Regeln_und_Modelle_kommen_aus_den_Tabellen_des_Kerns()
    {
        using var doc = JsonDocument.Parse(HostMessages.CentralStatsHints(Out()));
        var rules = doc.RootElement.GetProperty("rules");
        Assert.Equal(StatsHintRules.All.Select(r => r.Id), rules.EnumerateArray().Select(r => r.GetProperty("id").GetString()!));
        foreach (var (json, rule) in rules.EnumerateArray().Zip(StatsHintRules.All))
        {
            Assert.Equal(["id", "level", "scope", "source", "checkedOn", "checkedVersion", "limits"], Names(json));
            Assert.Equal((rule.Level, rule.Scope, rule.Source, rule.CheckedOn, rule.CheckedVersion), (json.GetProperty("level").GetString(),
                json.GetProperty("scope").GetString(), json.GetProperty("source").GetString(), json.GetProperty("checkedOn").GetString(),
                json.GetProperty("checkedVersion").GetString()));
            Assert.Equal(rule.Limits.OrderBy(l => l.Key), json.GetProperty("limits").EnumerateObject()
                .Select(l => KeyValuePair.Create(l.Name, l.Value.GetInt64())).OrderBy(l => l.Key));
        }
        Assert.Equal("""[{"name":"Haiku 5.5","limit":100000}]""", doc.RootElement.GetProperty("models").GetRawText());
    }

    [Fact]
    public void Wird_geprueft_ist_checkedAt_null()
    {
        using var doc = JsonDocument.Parse(HostMessages.CentralStatsHints(Out(list: "unreadable", failed: true, firstPass: true)));
        var root = doc.RootElement;
        Assert.Equal(JsonValueKind.Null, root.GetProperty("checkedAt").ValueKind);
        Assert.Equal("[]", root.GetProperty("projects").GetRawText());
        Assert.Equal("[]", root.GetProperty("items").GetRawText());
        Assert.Equal("[]", root.GetProperty("seen").GetRawText());
        Assert.Equal(("unreadable", true, true), (root.GetProperty("list").GetString(), root.GetProperty("failed").GetBoolean(),
            root.GetProperty("firstPass").GetBoolean()));
        Assert.Throws<ArgumentNullException>(() => HostMessages.CentralStatsHints(null!));
    }

    // ---- central-stats-hint

    private static string Items(int count) => "[" + string.Join(",", Enumerable.Range(0, count).Select(i => $$"""{"key":"k{{i}}","level":"info"}""")) + "]";

    private static string Msg(string? n = "3", string? action = "\"seen\"", string? items = """[{"key":"k1","level":"warn"}]""")
    {
        var json = "{\"type\":\"central-stats-hint\"";
        if (n is not null) json += ",\"n\":" + n;
        if (action is not null) json += ",\"action\":" + action;
        if (items is not null) json += ",\"items\":" + items;
        return json + "}";
    }

    [Fact]
    public void Handlung_gueltig()
    {
        var m = Assert.IsType<CentralStatsHintMessage>(P("""{"type":"central-stats-hint","n":1796060300001,"action":"seen","items":[{"key":"F--A\u001fhook\u001fx","level":"warn"},{"key":"k2","level":"info"}]}"""));
        Assert.Equal((1796060300001L, "seen"), (m.N, m.Action));
        Assert.Equal([("F--A\u001fhook\u001fx", "warn"), ("k2", "info")], m.Items);
        Assert.Equal("restore", Assert.IsType<CentralStatsHintMessage>(P(Msg(action: "\"restore\""))).Action);
        Assert.Equal(500, Assert.IsType<CentralStatsHintMessage>(P(Msg(items: Items(500)))).Items.Count);
        var longest = new string('k', 4096);
        Assert.Equal(longest, Assert.IsType<CentralStatsHintMessage>(P(Msg(items: $$"""[{"key":"{{longest}}","level":"info"}]"""))).Items[0].Key);
        Assert.Equal("central-stats-hint", WebMessageParser.TypeName(m));
    }

    public static TheoryData<string> Verworfene() =>
    [
        Msg(items: "[]"), Msg(items: Items(501)), Msg(items: null), Msg(items: "null"), Msg(items: "{}"), Msg(items: "\"k1\""),
        Msg(n: null), Msg(n: "null"), Msg(n: "\"3\""), Msg(n: "1.5"), Msg(n: "0"), Msg(n: "-1"), Msg(n: "9223372036854775808"),
        Msg(action: null), Msg(action: "null"), Msg(action: "\"hide\""), Msg(action: "\"Seen\""), Msg(action: "1"),
        Msg(items: """[{"key":"","level":"info"}]"""), Msg(items: $$"""[{"key":"{{new string('k', 4097)}}","level":"info"}]"""),
        Msg(items: """[{"level":"info"}]"""), Msg(items: """[{"key":5,"level":"info"}]"""), Msg(items: """[{"key":null,"level":"info"}]"""),
        Msg(items: """[{"key":"k1"}]"""), Msg(items: """[{"key":"k1","level":"error"}]"""), Msg(items: """[{"key":"k1","level":"Warn"}]"""),
        Msg(items: """[{"key":"k1","level":null}]"""), Msg(items: """["k1"]"""), Msg(items: "[null]"),
        Msg(items: """[{"key":"k1","level":"info"},{"key":"","level":"info"}]"""),   // ein falscher Eintrag verwirft alles
        Msg(items: """[{"key":"\ud800","level":"info"}]"""),
    ];

    [Theory]
    [MemberData(nameof(Verworfene))]
    public void Handlung_ungueltig_wird_verworfen(string json) => Assert.Null(P(json));

    [Fact]
    public void Nur_die_Zentrale_nimmt_die_Handlung_an()
    {
        var m = new CentralStatsHintMessage(1, "seen", [("k", "info")]);
        Assert.True(CentralMessages.Accepts(m, out var reason));
        Assert.Equal("", reason);
        Assert.False(AgentWindowMessages.Accepts(m, out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(TasksWindowMessages.Accepts(m, out _));
        Assert.False(PreviewWindowMessages.Accepts(m, "p1", out _));
        Assert.False(UsageWindowMessages.Accepts(m, out _));
        Assert.False(ArchiveWindowMessages.Accepts(m, out _));
        Assert.False(ArtifactWindowMessages.Accepts(m));

        // Hauptfenster: der Router verwirft jedes central-* außer central-open und kennt den Typ nicht.
        var router = File.ReadAllText(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App", "Hosting", "MessageRouter.cs"));
        Assert.Contains("case var central when WebMessageParser.TypeName(central).StartsWith(\"central-\", StringComparison.Ordinal):", router);
        Assert.DoesNotContain("CentralStatsHint", router);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App"), "MainWindow*.cs"))
            Assert.DoesNotContain("CentralStatsHint", File.ReadAllText(file));
    }
}
