// UsageLedgerTests.cs – Zählung und Bericht des UsageLedger
// Zweck: Kosten je Agentenart (einmal je message.id, neu und Cache getrennt), Ladungen von Anweisungsdateien mit Grund,
//        Read-Größen, größte Posten, Eichung des Schätzfaktors an der Markdown-Fassung von /context, Rückfall auf den
//        Hook InstructionsLoaded, kaputte Zeilen. Eigene kleine Zeilen-Hilfen (T.AssistantText schreibt ctx nur in
//        cache_read_input_tokens). UpdateActor – die Gruppe kommt beim Bericht aus dem
//        aktuellen Akteur je Schlüssel. Art (instructions/nested_memory, memory_type)
//        und Auslöser (trigger_file_path des Hooks) je Datei, ohne dass der Hook mitzählt.
// Stand: 2026-12-09
using System.Text.Json;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class UsageLedgerTests
{
    private static readonly UsageActor Main = new("main", ActorKind.Main, "Hauptsitzung");
    private static UsageActor Sub(string key, string type) => new(key, ActorKind.Subagent, type);

    private static string J(object o) => JsonSerializer.Serialize(o);

    private static string Assistant(string id, string? model, long input, long cacheCreate, long cacheRead, long output,
        string? uuid = null, object[]? content = null) => J(new
        {
            type = "assistant",
            uuid = uuid ?? "u-" + id + "-" + input + "-" + output,
            message = new
            {
                id,
                model,
                role = "assistant",
                content = content ?? [new { type = "text", text = "ok" }],
                usage = new { input_tokens = input, cache_creation_input_tokens = cacheCreate, cache_read_input_tokens = cacheRead, output_tokens = output },
            },
        });

    private static string ReadUse(string toolId, string path, string uuid) => J(new
    {
        type = "assistant",
        uuid,
        message = new { id = "m-" + toolId, model = "m", role = "assistant", content = new object[] { new { type = "tool_use", id = toolId, name = "Read", input = new { file_path = path } } } },
    });

    private static string ReadResult(string toolId, string text, bool isError, string uuid) => J(new
    {
        type = "user",
        uuid,
        message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = toolId, content = text, is_error = isError } } },
    });

    private static string Instructions(string uuid, params (string Path, string Content)[] files) => J(new
    {
        type = "attachment",
        uuid,
        attachment = new { type = "instructions", files = files.Select(f => new { path = f.Path, type = "Project", content = f.Content }).ToArray() },
    });

    private static string Nested(string uuid, string path, string content, bool isRule) => J(new
    {
        type = "attachment",
        uuid,
        attachment = new { type = "nested_memory", path, displayPath = path, content = new { path, type = "Project", content, isRule } },
    });

    private static string Compact(string uuid) => J(new { type = "system", subtype = "compact_boundary", uuid });

    private static string ReportLine(string uuid, string markdown, string timestamp = "2026-11-10T12:00:00.000Z") => J(new
    {
        type = "user",
        uuid,
        isMeta = true,
        timestamp,
        message = new { role = "user", content = markdown },
    });

    private static string Report(params (string Path, string Tokens)[] memory) =>
        "## Context Usage\n\n**Model:** m  \n**Tokens:** 10k / 1m (1%)\n\n### Memory Files\n\n| Type | Path | Tokens |\n|------|------|--------|\n"
        + string.Concat(memory.Select(m => $"| Project | {m.Path} | {m.Tokens} |\n"))
        + "\n### Skills\n\n| Skill | Source | Tokens |\n|-------|--------|--------|\n| dataviz | Built-in | ~480 |\n"
        + "\n### Other MCP tools, by server\n\n| Server | Tools | Tokens if all were loaded |\n|--------|-------|---------------------------|\n| srv | 3 | 4.2k |\nand 2 more |  | 6.7k\n"
        + "\n### Custom Agents\n\n| Agent Type | Source | Tokens |\n|------------|--------|--------|\n| helper | Plugin | 73 |\n";

    // --- Kosten ---

    [Fact]
    public void Usage_je_message_id_einmal_der_letzte_Wert()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, Assistant("m1", "mod", 1, 0, 0, 5, uuid: "a"));
        l.ApplyLine(Main, Assistant("m1", "mod", 1, 0, 0, 40, uuid: "b")); // Streaming: dieselbe Antwort, später mehr Ausgabe
        l.ApplyLine(Main, Assistant("m2", "mod", 2, 0, 0, 10));
        var row = l.Report().Agents.Single();
        Assert.Equal(1 + 40 + 2 + 10, row.New);
    }

    [Fact]
    public void Neu_und_Cache_getrennt()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, Assistant("m1", "mod", 3, 100, 5000, 7));
        var row = l.Report().Agents.Single();
        Assert.Equal(3 + 100 + 7, row.New);
        Assert.Equal(5000, row.Cached);
    }

    [Fact]
    public void Gruppen_nach_Agentenart_Teammate_Workflow()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, Assistant("m0", "a", 10, 0, 0, 10));
        l.ApplyLine(Sub("s1", "Explore"), Assistant("m1", "b", 20, 0, 0, 20));
        l.ApplyLine(Sub("s2", "Explore"), Assistant("m2", "c", 30, 0, 0, 30));
        l.ApplyLine(new UsageActor("t1", ActorKind.Teammate, "alice"), Assistant("m3", "b", 5, 0, 0, 5));
        l.ApplyLine(new UsageActor("w1", ActorKind.WorkflowAgent, "audit"), Assistant("m4", "b", 5, 0, 0, 5));
        var agents = l.Report().Agents;
        Assert.Equal(4, agents.Count);
        var explore = agents.Single(a => a.Group == "Explore");
        Assert.Equal(ActorKind.Subagent, explore.Kind);
        Assert.Equal(2, explore.Runs);
        Assert.Equal(100, explore.New);
        Assert.Equal(["b", "c"], explore.Models);
        Assert.Equal(ActorKind.Teammate, agents.Single(a => a.Group == "alice").Kind);
        Assert.Equal(ActorKind.WorkflowAgent, agents.Single(a => a.Group == "audit").Kind);
        Assert.Equal(1.0, agents.Sum(a => a.Share), 6);
        Assert.Equal(20d / 140d, agents.Single(a => a.Group == "Hauptsitzung").Share, 6);
    }

    [Fact]
    public void Kuenstliches_Modell_zaehlt_nicht_und_erscheint_nicht()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, Assistant("m1", "<synthetic>", 100, 0, 0, 100));
        l.ApplyLine(Main, Assistant("m2", "echt", 1, 0, 0, 2));
        var row = l.Report().Agents.Single();
        Assert.Equal(3, row.New);
        Assert.Equal(["echt"], row.Models);
    }

    // --- Lesezugriffe ---

    [Fact]
    public void Read_zaehlt_volle_Laenge_auch_ueber_20000_Zeichen()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, ReadUse("t1", @"C:\p\gross.txt", "u1"));
        l.ApplyLine(Main, ReadResult("t1", new string('x', 25_000), false, "u2"));
        var row = l.Report().Reads.Single();
        Assert.Equal(@"C:\p\gross.txt", row.Path);
        Assert.Equal(1, row.Count);
        Assert.Equal(12_500, row.TokensPerLoad); // 25 000 Zeichen / 2,0
        Assert.True(row.Approx);
        Assert.True(row.Big);
        Assert.Equal("Hauptsitzung", row.By.Single().Group);
    }

    [Fact]
    public void Read_mit_Fehler_zaehlt_nicht()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, ReadUse("t1", @"C:\p\a.txt", "u1"));
        l.ApplyLine(Main, ReadResult("t1", "File does not exist.", true, "u2"));
        Assert.Empty(l.Report().Reads);
    }

    [Fact]
    public void Gleiche_Zeile_zweimal_zaehlt_einmal()
    {
        var l = new UsageLedger();
        var lines = new[]
        {
            ReadUse("t1", @"C:\p\a.txt", "u1"), ReadResult("t1", new string('x', 100), false, "u2"),
            Instructions("u3", (@"C:\p\CLAUDE.md", new string('y', 100))),
            Assistant("m1", "mod", 1, 2, 3, 4, uuid: "u4"),
        };
        foreach (var line in lines) l.ApplyLine(Main, line); // Nachlesen
        foreach (var line in lines) l.ApplyLine(Main, line); // Weiterlesen derselben Zeilen
        var r = l.Report();
        Assert.Equal(1, r.Reads.Single().Count);
        Assert.Equal(1, r.Instructions.Single().Count);
        Assert.Equal(7, r.Agents.Single().New);
    }

    // --- Anweisungsdateien ---

    [Fact]
    public void instructions_beim_Start_und_nach_compact_mit_Grund()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, Instructions("u1", (@"C:\p\CLAUDE.md", "abc")));
        l.ApplyLine(Main, Compact("u2"));
        l.ApplyLine(Main, Instructions("u3", (@"C:\p\CLAUDE.md", "abc")));
        l.ApplyLine(Sub("s1", "Explore"), Instructions("u4", (@"C:\p\CLAUDE.md", "abc")));
        var row = l.Report().Instructions.Single();
        Assert.Equal(3, row.Count);
        Assert.Equal(["Start", "/compact", "Agent Explore"], row.Reasons);
        Assert.Equal([new CountBy("Hauptsitzung", 2, ActorKind.Main), new CountBy("Explore", 1, ActorKind.Subagent)], row.By);
        // derselbe Grund als Bedeutung (Agent mit Gruppe und Art), die Texte „Start“ und „/compact“ bleiben Text aus Claudes Daten
        Assert.Equal([new ReasonItem("Start", null, ActorKind.Subagent, "start"), new ReasonItem("/compact", null, ActorKind.Subagent, "compact"), new ReasonItem(null, "Explore", ActorKind.Subagent)], row.ReasonItems);
    }

    [Fact]
    public void nested_memory_Regel_und_Unterordner()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, Nested("u1", @"C:\p\regeln_\rules\a.md", "regel", true));
        l.ApplyLine(Main, Nested("u2", @"C:\p\unter\CLAUDE.md", "unter", false));
        var rows = l.Report().Instructions;
        Assert.Equal(["Regel"], rows.Single(r => r.Path.EndsWith("a.md")).Reasons);
        Assert.Equal(["Unterordner"], rows.Single(r => r.Path.EndsWith(@"unter\CLAUDE.md")).Reasons);
        // Code statt Wort
        Assert.Equal("rule", rows.Single(r => r.Path.EndsWith("a.md")).ReasonItems!.Single().Code);
        Assert.Equal("subfolder", rows.Single(r => r.Path.EndsWith(@"unter\CLAUDE.md")).ReasonItems!.Single().Code);
    }

    [Fact]
    public void Hook_Rueckfall_nur_ohne_attachments()
    {
        var l = new UsageLedger();
        l.ApplyInstructionsLoaded(Main, @"C:\p\CLAUDE.md", "Project", "session_start");
        var r = l.Report();
        Assert.True(r.HookFallback);
        Assert.Equal(1, r.Instructions.Single().Count);
        Assert.Equal(["Start"], r.Instructions.Single().Reasons);

        // Kommt danach die instructions-Zeile, zählt nur sie (der Hook meldet dieselbe Ladung früher).
        l.ApplyLine(Main, Instructions("u1", (@"C:\p\CLAUDE.md", "abcd")));
        r = l.Report();
        Assert.False(r.HookFallback);
        Assert.Equal(1, r.Instructions.Single().Count);
        Assert.Equal(2, r.Instructions.Single().TokensPerLoad);

        l.ApplyInstructionsLoaded(Main, @"C:\p\andere.md", "Project", "session_start");
        Assert.Single(l.Report().Instructions);
    }

    // --- Art und Auslöser ---

    private static string InstructionsTyped(string uuid, params (string Path, string Type)[] files) => J(new
    {
        type = "attachment",
        uuid,
        attachment = new { type = "instructions", files = files.Select(f => new { path = f.Path, type = f.Type, content = "x" }).ToArray() },
    });

    private static string NestedTyped(string uuid, string path, string kind, bool isRule = false) => J(new
    {
        type = "attachment",
        uuid,
        attachment = new { type = "nested_memory", path, displayPath = path, content = new { path, type = kind, content = "y", isRule } },
    });

    [Fact]
    public void Art_aus_instructions_und_nested_memory_roh()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, InstructionsTyped("i1", (@"C:\p\CLAUDE.md", "Project"), (@"C:\p\CLAUDE.local.md", "Local"),
            (@"C:\u\.claude\projects\x\memory\MEMORY.md", "AutoMem")));
        l.ApplyLine(Main, NestedTyped("n1", @"C:\p\unter\CLAUDE.md", "Kuriosum"));   // unbekannte Art: roh
        l.ApplyLine(Main, InstructionsTyped("i2", (@"C:\p\CLAUDE.md", "Project")));   // zweite Ladung: keine zweite Art
        l.ApplyLine(Main, ReadUse("t1", @"C:\p\a.txt", "a1"));
        l.ApplyLine(Main, ReadResult("t1", "inhalt", false, "b1"));
        var r = l.Report();
        string[] Kinds(string end) => [.. r.Instructions.Single(f => f.Path.EndsWith(end, StringComparison.Ordinal)).Kinds];
        Assert.Equal(["Project"], Kinds(@"p\CLAUDE.md"));
        Assert.Equal(["Local"], Kinds("CLAUDE.local.md"));
        Assert.Equal(["AutoMem"], Kinds("MEMORY.md"));
        Assert.Equal(["Kuriosum"], Kinds(@"unter\CLAUDE.md"));
        Assert.All(r.Instructions, f => Assert.Empty(f.Triggers));   // das Protokoll trägt keinen Auslöser
        Assert.Empty(r.Reads.Single().Kinds);
        Assert.Empty(r.Reads.Single().Triggers);
    }

    [Fact]
    public void Ausloeser_aus_dem_Hook_an_der_Zeile_aus_dem_Protokoll_ohne_zweite_Zaehlung()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, NestedTyped("n1", @"C:\p\unter\CLAUDE.md", "Project"));
        l.ApplyInstructionsLoaded(Main, "C:/p/unter/CLAUDE.md", "Project", "nested_traversal", "C:/p/unter/notiz.txt");
        // Derselbe Pfad von einem anderen Akteur: gehört nicht an diese Zeile (Zuordnung über Pfad und Akteur).
        l.ApplyInstructionsLoaded(Sub("a1", "Explore"), @"C:\p\unter\CLAUDE.md", "User", "nested_traversal", @"C:\p\unter\fremd.txt");
        var r = l.Report();
        Assert.False(r.HookFallback);
        var row = r.Instructions.Single();
        Assert.Equal(1, row.Count);   // der Hook zählt nicht mit
        Assert.Equal(["Unterordner"], row.Reasons);
        Assert.Equal(["Project"], row.Kinds);
        Assert.Equal([@"C:\p\unter\notiz.txt"], row.Triggers);   // normalisiert
    }

    [Fact]
    public void Hook_vor_und_nach_der_Protokollzeile()
    {
        var l = new UsageLedger();
        const string rule = @"C:\p\regeln_\rules\a.md";
        l.ApplyInstructionsLoaded(Main, rule, "Project", "path_glob_match", @"C:\p\x.txt");    // vor der Zeile
        l.ApplyLine(Main, NestedTyped("n1", rule, "Project", isRule: true));
        l.ApplyInstructionsLoaded(Main, rule, "Project", "path_glob_match", @"C:\p\y.txt");    // danach
        l.ApplyInstructionsLoaded(Main, rule, "Project", "path_glob_match", "C:/P/X.txt");     // derselbe Auslöser, andere Schreibweise
        var row = l.Report().Instructions.Single();
        Assert.Equal(1, row.Count);
        Assert.Equal(["Regel"], row.Reasons);
        Assert.Equal([@"C:\p\x.txt", @"C:\p\y.txt"], row.Triggers);
    }

    [Fact]
    public void Rueckfall_nur_aus_Hooks_traegt_Art_und_Ausloeser()
    {
        var l = new UsageLedger();
        l.ApplyInstructionsLoaded(Main, @"C:\u\.claude\CLAUDE.md", "User", "session_start");
        l.ApplyInstructionsLoaded(Main, @"C:\p\neu.md", "Neuartig", "include", @"C:\p\CLAUDE.md");   // unbekannte Art: roh
        var r = l.Report();
        Assert.True(r.HookFallback);
        Assert.Equal(["User"], r.Instructions.Single(f => f.Path.EndsWith("CLAUDE.md", StringComparison.Ordinal)).Kinds);
        var neu = r.Instructions.Single(f => f.Path.EndsWith("neu.md", StringComparison.Ordinal));
        Assert.Equal(["Neuartig"], neu.Kinds);
        Assert.Equal([@"C:\p\CLAUDE.md"], neu.Triggers);
    }

    [Fact]
    public void Neue_Gruppe_eines_Akteurs_gilt_fuer_alle_bisherigen_Zahlen()
    {
        // Der Tracker berichtigt Art und Typ später; die Zahlen folgen dem aktuellen Akteur je Schlüssel.
        var l = new UsageLedger();
        var vague = Sub("a1", "Agent");
        l.ApplyLine(vague, Assistant("m1", "m", 10, 0, 0, 5));
        l.ApplyLine(vague, Instructions("u1", (@"C:\p\CLAUDE.md", "x")));
        l.ApplyLine(vague, ReadUse("t1", @"C:\p\a.txt", "a1u"));
        l.ApplyLine(vague, ReadResult("t1", "inhalt", false, "b1"));
        Assert.Equal("Agent", l.Report().Agents.Single().Group);
        var before = l.Version;
        l.UpdateActor(new UsageActor("a1", ActorKind.Teammate, "kai"));
        Assert.True(l.Version > before);
        var r = l.Report();
        var row = Assert.Single(r.Agents);
        Assert.Equal(("kai", ActorKind.Teammate, 15L, 1), (row.Group, row.Kind, row.New, row.Runs));
        Assert.Equal("kai", r.Reads.Single().By.Single().Group);
        Assert.Equal("kai", r.Instructions.Single().By.Single().Group);
        Assert.Equal(["Agent kai"], r.Instructions.Single().Reasons);
        Assert.Equal([new ReasonItem(null, "kai", ActorKind.Teammate)], r.Instructions.Single().ReasonItems);
        Assert.Equal(ActorKind.Teammate, r.Instructions.Single().By.Single().Kind);
        var same = l.Version;
        l.UpdateActor(new UsageActor("a1", ActorKind.Teammate, "kai"));
        Assert.Equal(same, l.Version);   // unverändert: keine neue Version
    }

    // --- Größte Posten ---

    [Fact]
    public void Top_ohne_Agentenarten_erste_10_absteigend()
    {
        var l = new UsageLedger();
        for (var i = 1; i <= 12; i++)
        {
            l.ApplyLine(Main, ReadUse("t" + i, $@"C:\p\f{i}.txt", "a" + i));
            l.ApplyLine(Main, ReadResult("t" + i, new string('x', i * 100), false, "b" + i));
        }
        l.ApplyLine(Sub("s", "Explore"), Assistant("m1", "m", 999_999, 0, 0, 1));
        var top = l.Report().Top;
        Assert.Equal(10, top.Count);
        Assert.Equal("f12.txt", top[0].Name);
        Assert.Equal(top.OrderByDescending(t => t.TotalTokens).Select(t => t.TotalTokens), top.Select(t => t.TotalTokens));
        Assert.All(top, t => Assert.Equal("read", t.Kind));
        Assert.DoesNotContain(top, t => t.Name == "Explore");
    }

    [Fact]
    public void Top_nimmt_Skills_und_Agenten_nur_mit_Token_aus_der_Markdown_Fassung()
    {
        var l = new UsageLedger();
        Assert.Empty(l.Report().Top);
        l.ApplyLine(Main, ReportLine("r1", Report()));
        var top = l.Report().Top;
        Assert.Contains(top, t => t is { Kind: "skill", Name: "dataviz", TotalTokens: 480, Approx: true });
        Assert.Contains(top, t => t is { Kind: "agent-definition", Name: "helper", TotalTokens: 73, Approx: false });
        Assert.DoesNotContain(top, t => t.Name.Contains("weitere"));
    }

    [Fact]
    public void Mcp_wenn_alle_geladen_nicht_in_Top()
    {
        // „Other MCP tools, by server“ zählt „Tokens if all were loaded“ (deferred, nicht im Kontext).
        var l = new UsageLedger();
        l.ApplyLine(Main, ReportLine("r1", Report()));
        var r = l.Report();
        Assert.DoesNotContain(r.Top, t => t.Kind == "mcp");
        Assert.DoesNotContain(r.Top, t => t.Name == "srv");
        Assert.Contains(r.Context.Last!.McpServers, s => s is { Name: "srv", Tokens: 4200 });
    }

    [Fact]
    public void Gross_ab_mehr_als_10000_Token_je_Ladung()
    {
        var l = new UsageLedger(1.0); // 1 Zeichen = 1 Token
        l.ApplyLine(Main, ReadUse("t1", @"C:\p\a.txt", "a1"));
        l.ApplyLine(Main, ReadResult("t1", new string('x', 10_000), false, "b1"));
        l.ApplyLine(Main, ReadUse("t2", @"C:\p\b.txt", "a2"));
        l.ApplyLine(Main, ReadResult("t2", new string('x', 10_001), false, "b2"));
        var r = l.Report();
        Assert.False(r.Reads.Single(x => x.Path.EndsWith("a.txt")).Big);
        Assert.True(r.Reads.Single(x => x.Path.EndsWith("b.txt")).Big);
        Assert.False(r.Top.Single(x => x.Name == "a.txt").Big);
        Assert.True(r.Top.Single(x => x.Name == "b.txt").Big);
    }

    // --- Schätzung ---

    [Fact]
    public void Eichung_an_context()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, Instructions("u1", (@"C:\Projekt\CLAUDE.md", new string('x', 1090))));
        Assert.False(l.Report().Calibrated);
        l.ApplyLine(Main, ReportLine("r1", Report((@"C:\Projekt\CLAUDE.md", "554"), (@"C:\Projekt\CLAUDE.local.md", "178"))));
        var r = l.Report();
        Assert.True(r.Calibrated);
        Assert.Equal(1.968, r.CharsPerToken, 3);
        var file = r.Instructions.Single();
        Assert.Equal(554, file.TokensPerLoad); // genau, aus Claudes Tabelle
        Assert.False(file.Approx);
        Assert.False(r.Top.Single(t => t.Kind == "instruction").Approx);
        Assert.Equal(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero), r.Context.LastAt);
        Assert.Equal(10_000, r.Context.Last!.UsedTokens);
    }

    [Fact]
    public void Eichung_an_der_echten_Fassung()
    {
        var md = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "context", "context-usage-2.1.322.md"));
        var l = new UsageLedger();
        l.ApplyLine(Main, Instructions("u1", (@"C:\Projekt\CLAUDE.md", new string('x', 1090))));
        l.ApplyLine(Main, ReportLine("r1", md));
        var r = l.Report();
        Assert.True(r.Calibrated);
        Assert.Equal(1.968, r.CharsPerToken, 3);
        Assert.Equal(554, r.Instructions.Single().TokensPerLoad);
    }

    [Fact]
    public void Ohne_context_Faktor_2_und_ungefaehr()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, Instructions("u1", (@"C:\p\CLAUDE.md", new string('x', 1000))));
        var r = l.Report();
        Assert.False(r.Calibrated);
        Assert.Equal(2.0, r.CharsPerToken);
        Assert.Equal(500, r.Instructions.Single().TokensPerLoad);
        Assert.True(r.Instructions.Single().Approx);
        Assert.False(r.HookFallback);
    }

    // --- Kontext-Abschnitt ---

    [Fact]
    public void Namen_von_Skills_und_MCP_nur_aus_der_Hauptsitzung()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, J(new { type = "attachment", uuid = "a1", attachment = new { type = "skill_listing", skillCount = 2, names = new[] { "alpha", "beta" } } }));
        l.ApplyLine(Main, J(new { type = "attachment", uuid = "a2", attachment = new { type = "mcp_instructions_delta", addedNames = new[] { "srv1" } } }));
        l.ApplyLine(Sub("s1", "Explore"), J(new { type = "attachment", uuid = "a3", attachment = new { type = "skill_listing", names = new[] { "fremd" } } }));
        l.ApplyLine(Sub("s1", "Explore"), J(new { type = "attachment", uuid = "a4", attachment = new { type = "mcp_instructions_delta", addedNames = new[] { "fremd-srv" } } }));
        var c = l.Report().Context;
        Assert.Equal(["alpha", "beta"], c.SkillNames);
        Assert.Equal(["srv1"], c.McpServerNames);
        Assert.Null(c.Last);
    }

    // --- Robustheit ---

    [Fact]
    public void Unbekannte_Zeilen_werfen_nicht()
    {
        var l = new UsageLedger();
        string[] lines =
        [
            "", "   ", "nicht json", "{\"type\":", "[]", "42", "null", "\"text\"", "{}",
            """{"type":"assistant"}""", """{"type":"assistant","message":"text"}""",
            """{"type":"assistant","message":{"id":7,"model":[],"usage":"viel"}}""",
            """{"type":"assistant","message":{"id":"x","usage":{"input_tokens":"zehn","output_tokens":{}}}}""",
            """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":5,"content":{"a":1},"is_error":"ja"}]}}""",
            """{"type":"user","message":{"content":[null,1,"x",{"type":"tool_result"}]}}""",
            """{"type":"attachment","attachment":"text"}""",
            """{"type":"attachment","attachment":{"type":"instructions","files":[1,null,{"path":5},{"path":"C:\\a.md","content":7}]}}""",
            """{"type":"attachment","attachment":{"type":"nested_memory","content":"text"}}""",
            """{"type":"attachment","attachment":{"type":"skill_listing","names":"text"}}""",
            """{"type":"attachment","attachment":{"type":"mcp_instructions_delta","addedNames":[1,null,{}]}}""",
            """{"type":"system","subtype":7}""",
            """{"type":"user","isMeta":true,"message":{"content":"## Context Usage"}}""",
            // Ersatzzeichen in Feldnamen und Werten
            """{"type":"assistant","\ud800":1,"message":{"id":"\ud800","model":"\udc00x","usage":{"\ud800":1,"input_tokens":2}}}""",
            """{"type":"attachment","uuid":"\ud83d","attachment":{"type":"instructions","files":[{"path":"\ud800\\a.md","content":"\ud800"}]}}""",
            """{"type":"user","\ud800":1,"message":{"content":[{"type":"tool_result","tool_use_id":"\ud800","content":"\udc00"}]}}""",
        ];
        foreach (var line in lines) l.ApplyLine(Main, line);
        l.ApplyInstructionsLoaded(Main, "", null, null);
        l.ApplyInstructionsLoaded(Main, "\ud800.md", "\udc00", "\ud800");
        _ = l.Report(); // wirft nicht
    }

    [Fact]
    public void Reset_leert_alles()
    {
        var l = new UsageLedger();
        l.ApplyLine(Main, Assistant("m1", "mod", 1, 1, 1, 1));
        l.ApplyLine(Main, Instructions("u1", (@"C:\p\CLAUDE.md", "abc")));
        l.ApplyLine(Main, ReportLine("r1", Report((@"C:\p\CLAUDE.md", "5"))));
        l.ApplyInstructionsLoaded(Main, @"C:\p\x.md", null, "session_start");
        var before = l.Version;
        l.Reset();
        Assert.True(l.Version > before);
        var r = l.Report();
        Assert.Empty(r.Top);
        Assert.Empty(r.Agents);
        Assert.Empty(r.Instructions);
        Assert.Empty(r.Reads);
        Assert.Null(r.Context.Last);
        Assert.Empty(r.Context.SkillNames);
        Assert.False(r.Calibrated);
        Assert.False(r.HookFallback);
        Assert.Equal(2.0, r.CharsPerToken);
        // dieselben Zeilen zählen nach dem Reset wieder
        l.ApplyLine(Main, Assistant("m1", "mod", 1, 1, 1, 1));
        Assert.Equal(3, l.Report().Agents.Single().New);
    }

    [Fact]
    public void Version_steigt_nur_bei_Aenderung()
    {
        var l = new UsageLedger();
        var line = Assistant("m1", "mod", 1, 1, 1, 1);
        l.ApplyLine(Main, line);
        var v = l.Version;
        Assert.True(v > 0);
        l.ApplyLine(Main, line);
        l.ApplyLine(Main, "kaputt");
        Assert.Equal(v, l.Version);
    }
}
