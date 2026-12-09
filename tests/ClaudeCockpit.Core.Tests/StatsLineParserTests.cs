// StatsLineParserTests.cs – Zeilenleser der Statistik
// Zweck: Antworten mit Cache und Effort, Werkzeuge (tool, mcp, skill, agentcall), Ergebnisse mit Bildern, Skills von Hand und
//        geladene Skill-Inhalte, Kopien in api-request-blob, kaputte Zeilen. Zeilen künstlich in der Fabrik StatsLines.
// Stand: 2026-12-01
using System.Text.Json;
using ClaudeCockpit.Core.Stats;

namespace ClaudeCockpit.Core.Tests;

internal static class StatsLines
{
    public static string J(object o) => JsonSerializer.Serialize(o);

    public static string Assistant(string? id, string? model, object usage, object[]? content = null, string? effort = "high",
        string? uuid = "u1", string? cwd = "F:\\Proj", bool sidechain = false, string ts = "2026-11-24T10:00:00.000Z") => J(new Dictionary<string, object?>
        {
            ["type"] = "assistant",
            ["uuid"] = uuid,
            ["timestamp"] = ts,
            ["cwd"] = cwd,
            ["isSidechain"] = sidechain,
            ["effort"] = effort,
            ["message"] = new Dictionary<string, object?>
            {
                ["id"] = id,
                ["model"] = model,
                ["role"] = "assistant",
                ["content"] = content ?? [new { type = "text", text = "ok" }],
                ["usage"] = usage,
            },
        });

    public static object Usage(long input = 1, long output = 2, long read = 3, long write = 0, object? split = null)
    {
        var d = new Dictionary<string, object?>
        {
            ["input_tokens"] = input, ["output_tokens"] = output, ["cache_read_input_tokens"] = read,
            ["cache_creation_input_tokens"] = write,
        };
        if (split is not null) d["cache_creation"] = split;
        return d;
    }

    public static string ToolUse(string name, object input, string id = "t1") =>
        Assistant("m-" + id, "claude-x", Usage(), [new { type = "tool_use", id, name, input }]);

    public static string UserResults(params object[] blocks) => J(new
    {
        type = "user", uuid = "ur", timestamp = "2026-11-24T10:00:01.000Z", message = new { role = "user", content = blocks },
    });

    public static string Command(string name, string uuid = "cmd1") => J(new
    {
        type = "user", uuid, timestamp = "2026-11-24T10:00:00.000Z",
        message = new { role = "user", content = $"<command-message>{name}</command-message>\n<command-name>/{name}</command-name>\n<command-args>x</command-args>" },
    });

    public static string Meta(object content, string? sourceToolUseId = null, string? parentUuid = null, string uuid = "meta1")
    {
        var d = new Dictionary<string, object?>
        {
            ["type"] = "user", ["uuid"] = uuid, ["isMeta"] = true, ["message"] = new { role = "user", content },
        };
        if (sourceToolUseId is not null) d["sourceToolUseID"] = sourceToolUseId;
        if (parentUuid is not null) d["parentUuid"] = parentUuid;
        return J(d);
    }

    /// <summary>Anhangszeile in der Feldfolge von Claude (parentUuid, isSidechain, attachment, type, uuid, timestamp, cwd, version).</summary>
    public static string Attachment(object attachment, string? uuid = "a1", string? version = "2.1.300", string? cwd = "F:/Proj",
        string? parentUuid = null, bool sidechain = false, string? ts = "2026-11-30T10:00:00.000Z", string? agentId = null)
    {
        var d = new Dictionary<string, object?> { ["parentUuid"] = parentUuid, ["isSidechain"] = sidechain };
        if (agentId is not null) d["agentId"] = agentId;   // Agentenprotokolle tragen es vor dem Anhang
        d["attachment"] = attachment;
        d["type"] = "attachment";
        if (ts is not null) d["timestamp"] = ts;
        d["cwd"] = cwd;
        if (uuid is not null) d["uuid"] = uuid;
        if (version is not null) d["version"] = version;
        return J(d);
    }
}

public sealed class StatsLineParserTests
{
    private static StatsLine P(string json) => StatsLineParser.Parse(json)!;

    [Fact]
    public void Antwort_mit_usage_und_Effort()
    {
        var line = P(StatsLines.Assistant("m1", "claude-opus", StatsLines.Usage(10, 20, 30, 40), effort: "xhigh"));
        var a = line.Answer!;
        Assert.Equal("m1", a.Key);
        Assert.Equal("claude-opus", a.Model);
        Assert.Equal("xhigh", a.Effort);
        Assert.Equal(10, a.Usage.Input);
        Assert.Equal(20, a.Usage.Output);
        Assert.Equal(30, a.Usage.Read);
        Assert.Equal(40, a.Usage.Write5m);
        Assert.Equal(80, a.Usage.Context);
        Assert.Equal(100, a.Usage.Total);
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero), a.At);
        Assert.Equal("F:\\Proj", line.Cwd);
        Assert.Null(P(StatsLines.Assistant("m1", "claude-opus", StatsLines.Usage(), effort: null)).Answer!.Effort);
    }

    [Fact]
    public void Kuenstliches_Modell_keine_Antwort()
        => Assert.Null(P(StatsLines.Assistant("m1", "<synthetic>", StatsLines.Usage())).Answer);

    [Fact]
    public void Ohne_message_id_Schluessel_aus_uuid()
    {
        var a = P(StatsLines.Assistant(null, "claude-x", StatsLines.Usage(), uuid: "abc")).Answer!;
        Assert.Equal("u:abc", a.Key);
    }

    [Fact]
    public void Cache_schreiben_5m_und_1h_getrennt()
    {
        var u = P(StatsLines.Assistant("m", "x", StatsLines.Usage(write: 12,
            split: new { ephemeral_5m_input_tokens = 5, ephemeral_1h_input_tokens = 7 }))).Answer!.Usage;
        Assert.Equal(5, u.Write5m);
        Assert.Equal(7, u.Write1h);
    }

    [Fact]
    public void Ohne_Aufteilung_als_5m()
    {
        var u = P(StatsLines.Assistant("m", "x", StatsLines.Usage(write: 12))).Answer!.Usage;
        Assert.Equal(12, u.Write5m);
        Assert.Equal(0, u.Write1h);
    }

    [Fact]
    public void Werkzeug_MCP_Skill_und_Agent_getrennt()
    {
        var tool = P(StatsLines.ToolUse("Bash", new { command = "ls" })).Uses.Single();
        Assert.Equal(("tool", "Bash", "t1"), (tool.Kind, tool.Key, tool.Id));
        Assert.Null(tool.File);

        var mcp = P(StatsLines.ToolUse("mcp__srv__lesen", new { })).Uses.Single();
        Assert.Equal("mcp", mcp.Kind);

        var skill = P(StatsLines.ToolUse("Skill", new { skill = "brainstorming", args = "x" })).Uses.Single();
        Assert.Equal(("skill", "brainstorming"), (skill.Kind, skill.Key));

        var agent = P(StatsLines.ToolUse("Agent", new { subagent_type = "pruefer", prompt = "p" })).Uses.Single();
        Assert.Equal("agentcall", agent.Kind);
        Assert.Equal("pruefer", agent.AgentType);

        Assert.Null(P(StatsLines.ToolUse("Agent", new { prompt = "p" })).Uses.Single().AgentType);
    }

    [Fact]
    public void MCP_Server_bis_zum_letzten_Doppelunterstrich()
    {
        var mcp = P(StatsLines.ToolUse("mcp__claude_ai_Claude_Docs__read", new { })).Uses.Single();
        Assert.Equal("claude_ai_Claude_Docs/read", mcp.Key);
        Assert.Equal("claude_ai_Claude_Docs/batch", P(StatsLines.ToolUse("mcp__claude_ai_Claude_Docs__batch", new { })).Uses.Single().Key);
        Assert.Equal("a__b/c", P(StatsLines.ToolUse("mcp__a__b__c", new { })).Uses.Single().Key);
        Assert.Equal("my-srv_x/do_it-now", P(StatsLines.ToolUse("mcp__my-srv_x__do_it-now", new { })).Uses.Single().Key);
    }

    [Fact]
    public void Task_wie_Agent_als_agentcall()
    {
        var use = P(StatsLines.ToolUse("Task", new { subagent_type = "pruefer" })).Uses.Single();
        Assert.Equal(("agentcall", "Agent", "pruefer"), (use.Kind, use.Key, use.AgentType));
    }

    [Fact]
    public void Skill_ohne_Namen_ist_ein_Werkzeug()
    {
        foreach (var input in new object[] { new { }, new { skill = "" }, new { args = "x" } })
        {
            var use = P(StatsLines.ToolUse("Skill", input)).Uses.Single();
            Assert.Equal(("tool", "Skill"), (use.Kind, use.Key));
        }
    }

    [Fact]
    public void Unvollstaendige_Antworten_ohne_Answer()
    {
        // ohne Zeitstempel
        var ohneZeit = StatsLines.J(new { type = "assistant", uuid = "u", message = new { id = "m", model = "x", usage = new { input_tokens = 1 } } });
        Assert.Null(P(ohneZeit).Answer);
        // ohne Modell
        Assert.Null(P(StatsLines.Assistant("m", null, StatsLines.Usage())).Answer);
        // ohne usage
        var ohneUsage = StatsLines.J(new { type = "assistant", uuid = "u", timestamp = "2026-11-24T10:00:00Z", message = new { id = "m", model = "x" } });
        Assert.Null(P(ohneUsage).Answer);
    }

    [Fact]
    public void Teilweise_cache_creation_fehlendes_Feld_ist_null()
    {
        var u = P(StatsLines.Assistant("m", "x", StatsLines.Usage(write: 9, split: new { ephemeral_1h_input_tokens = 4 }))).Answer!.Usage;
        Assert.Equal(0, u.Write5m);
        Assert.Equal(4, u.Write1h);
    }

    [Fact]
    public void User_ohne_message_liefert_Zeile_ohne_Inhalt()
    {
        var line = P("""{"type":"user","uuid":"u9","parentUuid":"p9","cwd":"F:\\Proj"}""");
        Assert.Equal(("F:\\Proj", "u9", "p9"), (line.Cwd, line.LineUuid, line.ParentUuid));
        Assert.Null(line.Answer);
        Assert.Empty(line.Uses);
        Assert.Empty(line.Results);
        Assert.Null(line.UserSkill);
        Assert.Null(line.SkillContentChars);
    }

    [Fact]
    public void Read_mit_Datei_relativ_zum_cwd_Gross_Klein_und_Schraegstrich()
    {
        var use = P(StatsLines.ToolUse("Read", new { file_path = "f:\\proj\\Src\\A.cs" })).Uses.Single();
        Assert.Equal("Src/A.cs", use.File);
        Assert.Equal("Src/A.cs", StatsLineParser.RelativeFile("F:/Proj/Src/A.cs", "F:\\Proj\\"));
    }

    [Fact]
    public void Datei_ausserhalb_des_Projekts_voller_Pfad()
    {
        Assert.Equal("C:\\x\\y.txt", StatsLineParser.RelativeFile("C:\\x\\y.txt", "F:\\Proj"));
        Assert.Equal("F:\\ProjX\\a.cs", StatsLineParser.RelativeFile("F:\\ProjX\\a.cs", "F:\\Proj"));
        Assert.Equal("C:\\x\\y.txt", StatsLineParser.RelativeFile("C:\\x\\y.txt", null));
    }

    [Fact]
    public void Ergebnis_Text_als_Feld_und_als_Bloecke()
    {
        var r = P(StatsLines.UserResults(
            new { type = "tool_result", tool_use_id = "a", content = "12345" },
            new { type = "tool_result", tool_use_id = "b", content = new object[] { new { type = "text", text = "ab" }, new { type = "text", text = "cde" } } })).Results;
        Assert.Equal(2, r.Count);
        Assert.Equal(("a", 5L, 0), (r[0].ToolUseId, r[0].Chars, r[0].Images));
        Assert.Equal(("b", 5L, 0), (r[1].ToolUseId, r[1].Chars, r[1].Images));
    }

    [Fact]
    public void Bild_im_Ergebnis_ohne_Zeichen()
    {
        var r = P(StatsLines.UserResults(new
        {
            type = "tool_result", tool_use_id = "i",
            content = new object[] { new { type = "image", source = new { type = "base64", media_type = "image/png", data = new string('A', 5000) } } },
        })).Results.Single();
        Assert.Equal(0, r.Chars);
        Assert.Equal(1, r.Images);
    }

    [Fact]
    public void Skill_von_Hand_aus_command_name()
    {
        var line = P(StatsLines.Command("brainstorming", "c9"));
        Assert.Equal("brainstorming", line.UserSkill);
        Assert.Equal("c9", line.LineUuid);
        Assert.Null(P(StatsLines.UserResults()).UserSkill);
    }

    [Fact]
    public void Skill_Inhalt_nach_PF_1()
    {
        var mit = P(StatsLines.Meta(new object[] { new { type = "text", text = "Base directory" }, new { type = "text", text = "xyz" } }, sourceToolUseId: "t7"));
        var res = mit.Results.Single();
        Assert.Equal(("t7", 17L, 0), (res.ToolUseId, res.Chars, res.Images));
        Assert.Null(mit.SkillContentChars);

        var mitText = P(StatsLines.Meta("abcd", sourceToolUseId: "t8"));
        Assert.Equal(4, mitText.Results.Single().Chars);

        var ohne = P(StatsLines.Meta("Run the workflow", parentUuid: "cmd1"));
        Assert.Equal(16, ohne.SkillContentChars);
        Assert.Equal("cmd1", ohne.ParentUuid);
        Assert.Empty(ohne.Results);

        var caveat = P(StatsLines.Meta("<local-command-caveat>Caveat</local-command-caveat>", parentUuid: "cmd2"));
        Assert.Null(caveat.SkillContentChars);
    }

    [Fact]
    public void Anfrage_Kopien_api_request_blob_ergeben_nichts()
    {
        var blob = StatsLines.J(new
        {
            type = "api-request-blob",
            uuid = "b1",
            message = new
            {
                role = "assistant",
                content = new object[] { new { type = "tool_use", id = "t1", name = "Read", input = new { file_path = "a" } } },
                usage = new { input_tokens = 1, output_tokens = 1 },
            },
        });
        Assert.Null(StatsLineParser.Parse(blob));
        Assert.Null(StatsLineParser.Parse("""{"type":"api-request","params":{"model":"x"}}"""));
        Assert.Null(StatsLineParser.Parse("""{"type":"attachment","uuid":"a"}"""));
    }

    [Fact]
    public void Kaputte_Zeile_null()
    {
        Assert.Null(StatsLineParser.Parse("{kaputt"));
        Assert.Null(StatsLineParser.Parse(""));
        Assert.Null(StatsLineParser.Parse("[1,2]"));
        Assert.Null(StatsLineParser.Parse("""{"type":"assistant","message":5}"""));
    }

    [Fact]
    public void Sidechain_erkannt()
    {
        Assert.True(P(StatsLines.Assistant("m", "x", StatsLines.Usage(), sidechain: true)).Sidechain);
        Assert.False(P(StatsLines.Assistant("m", "x", StatsLines.Usage())).Sidechain);
    }

    [Fact]
    public void Read_traegt_den_vollen_Pfad_unveraendert_andere_Werkzeuge_nicht()
    {
        var read = P(StatsLines.ToolUse("Read", new { file_path = "F:/Proj/src/A.cs" }, "r1")).Uses.Single();
        Assert.Equal("F:/Proj/src/A.cs", read.FullPath);
        Assert.Equal("src/A.cs", read.File);
        Assert.Null(P(StatsLines.ToolUse("Bash", new { command = "ls" }, "b1")).Uses.Single().FullPath);
    }

    [Fact]
    public void Anhangszeile_mit_Treffer_hat_kein_Cwd_keine_Antwort_und_traegt_die_Hinweise()
    {
        var line = P(StatsLines.Attachment(new { type = "nested_memory", path = "F:/Proj/X.md", content = new { content = "a > Only the start of this file is shown." } }));
        Assert.Null(line.Cwd);
        Assert.Null(line.Answer);
        Assert.Empty(line.Uses);
        Assert.Empty(line.Results);
        Assert.Equal("a1", line.LineUuid);
        Assert.Equal("F:/Proj", line.Hints!.Cwd);
        Assert.Equal("2.1.300", line.Hints.Version);
        Assert.Equal("H3", line.Hints.Sightings.Single().Rule);
    }

    [Fact]
    public void Anhangszeile_ohne_Treffer_oder_unbekannter_Art_ist_null()
    {
        Assert.Null(StatsLineParser.Parse(StatsLines.Attachment(new { type = "task_reminder" })));
        Assert.Null(StatsLineParser.Parse(StatsLines.Attachment(new { type = "nested_memory", path = "p", content = new { content = "ok" } })));
    }

    [Fact]
    public void Anhangszeile_ohne_uuid_und_version_liefert_die_Zeile_mit_null()
    {
        var line = P(StatsLines.Attachment(new { type = "read_truncation_notice", banner = "[Truncated: PARTIAL view x", toolUseID = "t9" }, uuid: null, version: null));
        Assert.Null(line.LineUuid);
        Assert.Null(line.Hints!.Version);
        Assert.Equal("t9", line.Hints.Sightings.Single().ToolUseId);
    }

    [Fact]
    public void Ergebnis_mit_Fehler_von_Read_und_persisted_output_gibt_ResultHints()
    {
        var line = P(StatsLines.UserResults(
            new { type = "tool_result", tool_use_id = "r1", is_error = true, content = "File content (35464 tokens) exceeds maximum allowed tokens (25000). Use offset" },
            new { type = "tool_result", tool_use_id = "m1", content = new object[] { new { type = "text", text = "<persisted-output> Saved" } } },
            new { type = "tool_result", tool_use_id = "x1", content = "gewoehnlich" }));
        Assert.Equal(["H9", "H10"], line.ResultHints!.Select(h => h.Rule).ToArray());
        Assert.Equal("r1", line.ResultHints![0].ToolUseId);
        Assert.Equal(3, line.Results.Count);
        Assert.Null(P(StatsLines.UserResults(new { type = "tool_result", tool_use_id = "x", content = "ok" })).ResultHints);
    }
}
