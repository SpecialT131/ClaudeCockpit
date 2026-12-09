// StatsHintParserTests.cs – Formen der Hinweiszeilen
// Zweck: Je Regel ein Treffer, gleiche Wörter an falscher Stelle ergeben nichts, Zahlen nur bei sicherer Form, Stand der drei Arten,
//        Vorfilter. Alle Zeilen künstlich und gekürzt (Schlüssel gemessen am 2026-11-30), nie Echtdaten.
// Stand: 2026-12-01
using System.Text.Json;
using ClaudeCockpit.Core.Stats;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsHintParserTests
{
    private const string Persisted = "<persisted-output>\nOutput too large";

    private static StatsHints? Read(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return StatsHintParser.ReadAttachment(doc.RootElement);
    }

    private static string Att(object attachment) => StatsLines.Attachment(attachment);

    private static string Lines(int n, bool trailing) => string.Join("\n", Enumerable.Range(1, n).Select(i => "zeile " + i)) + (trailing ? "\n" : "");


    [Fact]
    public void H2_Liste_zweiter_Eintrag_gekuerzt_ergibt_Index_1()
    {
        var h = Read(Att(new { type = "hook_additional_context", hookEvent = "SessionStart", hookName = "SessionStart:startup", content = new[] { "kurz", Persisted } }))!;
        var s = Assert.Single(h.Sightings);
        Assert.Equal(("H2", 1, "SessionStart\u001fSessionStart:startup"), (s.Rule, s.Index, s.Subject));
        Assert.Null(h.Stand);
    }

    [Fact]
    public void H2_beide_Eintraege_gekuerzt_ergibt_zwei_Vorkommen_und_Zeichenkette_Index_0()
    {
        var two = Read(Att(new { type = "hook_additional_context", hookEvent = "E", hookName = "N", content = new[] { Persisted, Persisted } }))!;
        Assert.Equal([0, 1], two.Sightings.Select(x => x.Index).ToArray());
        var one = Read(Att(new { type = "hook_additional_context", hookEvent = "E", hookName = "N", content = Persisted }))!;
        Assert.Equal(0, Assert.Single(one.Sightings).Index);
    }

    [Fact]
    public void H2_Wort_mitten_im_Text_oder_in_hook_success_ergibt_nichts()
    {
        Assert.Null(Read(Att(new { type = "hook_additional_context", hookEvent = "E", hookName = "N", content = new[] { "x <persisted-output> y" } })));
        Assert.Null(Read(Att(new { type = "hook_success", hookEvent = "E", hookName = "N", content = Persisted })));
    }


    [Fact]
    public void H3_Ende_des_Inhalts_trifft_mit_Pfad_als_Gegenstand()
    {
        var h = Read(Att(new { type = "nested_memory", path = "F:\\Proj\\sub\\CLAUDE.md", content = new { type = "Project", content = "text\n\n> Only the start of this file is shown.\n" } }))!;
        var s = Assert.Single(h.Sightings);
        Assert.Equal(("H3", "F:\\Proj\\sub\\CLAUDE.md"), (s.Rule, s.Subject));
    }

    [Fact]
    public void H3_Satz_mitten_im_Text_ergibt_nichts()
    {
        Assert.Null(Read(Att(new { type = "nested_memory", path = "p", content = new { content = "> Only the start of this file is shown.\nund weiter" } })));
    }


    [Fact]
    public void H9_Banner_mit_Zahlen()
    {
        var h = Read(Att(new { type = "read_truncation_notice", toolUseID = "toolu_1", banner = "[Truncated: PARTIAL view of a.txt (28544 tokens, cap 25000)]" }))!;
        var s = Assert.Single(h.Sightings);
        Assert.Equal("H9", s.Rule);
        Assert.Equal("toolu_1", s.ToolUseId);
        Assert.Equal(new HintNumbers(28544, 25000, "token"), s.Numbers);
    }

    [Fact]
    public void H9_Banner_ohne_Zahlen_oder_mit_Ueberlauf_hat_keine_Numbers_und_wirft_nicht()
    {
        Assert.Null(Assert.Single(Read(Att(new { type = "read_truncation_notice", toolUseID = "t", banner = "[Truncated: PARTIAL view of a.txt]" }))!.Sightings).Numbers);
        Assert.Null(Assert.Single(Read(Att(new { type = "read_truncation_notice", toolUseID = "t", banner = "[Truncated: PARTIAL view (99999999999999999999999 tokens, cap 5)]" }))!.Sightings).Numbers);
    }

    [Fact]
    public void H9_Banner_nicht_am_Anfang_ergibt_nichts()
    {
        Assert.Null(Read(Att(new { type = "read_truncation_notice", toolUseID = "t", banner = "Hinweis: [Truncated: PARTIAL view (1 tokens, cap 2)]" })));
    }


    [Fact]
    public void H9_Fehler_Token_und_KB_mit_Zahlen_sonst_ohne()
    {
        var t = StatsHintParser.ReadResult("t1", "File content (35464 tokens) exceeds maximum allowed tokens (25000). Use offset and limit", true)!;
        Assert.Equal(("H9", "t1", new HintNumbers(35464, 25000, "token")), (t.Rule, t.ToolUseId, t.Numbers));
        var k = StatsHintParser.ReadResult("t2", "File content (300KB) exceeds maximum allowed size (256KB). Use", true)!;
        Assert.Equal(new HintNumbers(300, 256, "kb"), k.Numbers);
        var n = StatsHintParser.ReadResult("t3", "File content exceeds maximum allowed something", true);
        Assert.Null(n);
        var o = StatsHintParser.ReadResult("t4", "File content (x tokens) exceeds maximum allowed tokens (y)", true)!;
        Assert.Equal("H9", o.Rule);
        Assert.Null(o.Numbers);
    }

    [Fact]
    public void H9_Fehler_ohne_is_error_oder_mitten_im_Text_ergibt_nichts()
    {
        Assert.Null(StatsHintParser.ReadResult("t", "File content (1 tokens) exceeds maximum allowed tokens (2)", false));
        Assert.Null(StatsHintParser.ReadResult("t", "Ausgabe: File content (1 tokens) exceeds maximum allowed tokens (2)", true));
    }

    [Fact]
    public void H10_Anfang_oder_Satz_in_den_ersten_300_Zeichen_aber_nicht_dahinter()
    {
        Assert.Equal("H10", StatsHintParser.ReadResult("t", Persisted, false)!.Rule);
        Assert.Equal("H10", StatsHintParser.ReadResult("t", "Error: result (99 tokens) exceeds maximum allowed tokens. Output has been saved to F:\\x", false)!.Rule);
        Assert.Null(StatsHintParser.ReadResult("t", new string('a', 300) + " exceeds maximum allowed tokens. Output has been saved to x", false));
        Assert.Null(StatsHintParser.ReadResult("t", "xx<persisted-output>", false));
    }

    [Fact]
    public void ReadResult_trifft_H9_so_nie_auch_H10()
    {
        var s = StatsHintParser.ReadResult("t", "File content (5 tokens) exceeds maximum allowed tokens (3). exceeds maximum allowed tokens. Output has been saved to x", true)!;
        Assert.Equal("H9", s.Rule);
    }

    // --- Stand: instructions ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Instructions_200_Zeilen_mit_und_ohne_Schlusszeilenumbruch_ergeben_200(bool trailing)
    {
        var content = Lines(200, trailing);
        var h = Read(Att(new { type = "instructions", files = new[] { new { path = "F:\\Proj\\CLAUDE.md", type = "Project", content } } }))!;
        var f = Assert.Single(h.Stand!.Files);
        Assert.Equal("instructions", h.Stand.Kind);
        Assert.Equal(200, f.Lines);
        Assert.Equal(content.Length, f.Chars);
        Assert.False(f.MemoryCut);
    }

    [Fact]
    public void Instructions_leer_ergibt_0_Zeilen_und_mit_changed_keinen_Stand()
    {
        Assert.Equal(0, Read(Att(new { type = "instructions", files = new[] { new { path = "p", type = "User", content = "\n" } } }))!.Stand!.Files[0].Lines);
        Assert.Null(Read(Att(new { type = "instructions", changed = true, files = new[] { new { path = "p", type = "User", content = "x" } } })));
    }

    [Fact]
    public void AutoMem_mit_WARNING_in_der_letzten_Zeile_ist_gekuerzt_mit_Zahlen()
    {
        var c = "# Memory\n- a\n\n> WARNING: MEMORY.md is 312 lines (limit: 200). Only part was loaded.";
        var f = Read(Att(new { type = "instructions", files = new[] { new { path = "m", type = "AutoMem", content = c } } }))!.Stand!.Files[0];
        Assert.True(f.MemoryCut);
        Assert.Equal(new HintNumbers(312, null, "lines"), f.MemoryNumbers);
        var f2 = Read(Att(new { type = "instructions", files = new[] { new { path = "m", type = "AutoMem", content = "x\nWARNING: MEMORY.md is 9000 chars\n" } } }))!.Stand!.Files[0];
        Assert.Equal(new HintNumbers(9000, null, "chars"), f2.MemoryNumbers);
        var f3 = Read(Att(new { type = "instructions", files = new[] { new { path = "m", type = "AutoMem", content = "x\nWARNING: MEMORY.md is zu lang" } } }))!.Stand!.Files[0];
        Assert.True(f3.MemoryCut);
        Assert.Null(f3.MemoryNumbers);
    }

    [Fact]
    public void AutoMem_WARNING_mitten_im_Text_oder_anderer_Typ_ist_nicht_gekuerzt()
    {
        var mid = "WARNING: MEMORY.md is 5 lines\nund danach noch Text";
        Assert.False(Read(Att(new { type = "instructions", files = new[] { new { path = "m", type = "AutoMem", content = mid } } }))!.Stand!.Files[0].MemoryCut);
        Assert.False(Read(Att(new { type = "instructions", files = new[] { new { path = "m", type = "Project", content = "WARNING: MEMORY.md is 5 lines" } } }))!.Stand!.Files[0].MemoryCut);
    }

    // --- Stand: skills ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Skills_mehrzeilige_Beschreibung_und_Namenspraefix_zaehlen_richtig()
    {
        var content = "- foo: Beschreibung\n- foo-bar\n  zweite Zeile mit - foo\n- baz: lang";
        var h = Read(Att(new { type = "skill_listing", isInitial = true, names = new[] { "foo", "foo-bar", "baz" }, content }))!;
        Assert.Equal("skills", h.Stand!.Kind);
        Assert.Equal(3, h.Stand.Total);
        Assert.Equal(1, h.Stand.Count);
        Assert.Equal(["foo-bar"], h.Stand.Names.ToArray());
    }

    [Fact]
    public void Skills_nur_der_Name_ohne_Beschreibung_wird_genannt_und_hoechstens_10()
    {
        var one = Read(Att(new { type = "skill_listing", isInitial = true, names = new[] { "mit", "ohne" }, content = "- mit: ja\n- ohne" }))!.Stand!;
        Assert.Equal(["ohne"], one.Names.ToArray());
        var many = Enumerable.Range(1, 15).Select(i => "s" + i).ToArray();
        var h = Read(Att(new { type = "skill_listing", isInitial = true, names = many, content = string.Join("\n", many.Select(n => "- " + n)) }))!.Stand!;
        Assert.Equal(15, h.Count);
        Assert.Equal(10, h.Names.Count);
    }

    [Fact]
    public void Skills_nicht_initial_ergibt_nichts()
    {
        Assert.Null(Read(Att(new { type = "skill_listing", isInitial = false, names = new[] { "a" }, content = "- a" })));
    }

    // --- Stand: agents ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Agents_ohne_eingebaute_Tokens_aus_Name_und_Beschreibung_ohne_Tools()
    {
        var att = new
        {
            type = "agent_listing_delta", isInitial = true,
            addedTypes = new[] { "general-purpose", "mein-agent", "plug", "kaputt" },
            builtInTypes = new[] { "general-purpose" }, builtInPluginTypes = new[] { "plug" },
            addedLines = new[] { "- general-purpose: eingebaut (Tools: *)", "- mein-agent: " + new string('x', 30) + " (Tools: Read, Bash)", "- plug: egal", "kaputt ohne Form" },
        };
        var s = Read(Att(att))!.Stand!;
        Assert.Equal("agents", s.Kind);
        Assert.Equal((10 + 30) / 4, s.Tokens);
        Assert.Equal(1, s.Count);
        Assert.Equal(2, s.Total);
    }

    [Fact]
    public void Agents_Zeile_ohne_Doppelpunkt_zaehlt_0_und_nicht_initial_ergibt_nichts()
    {
        var s = Read(Att(new { type = "agent_listing_delta", isInitial = true, addedTypes = new[] { "a" }, addedLines = new[] { "- a ohne Beschreibung" } }))!.Stand!;
        Assert.Equal(0, s.Tokens);
        Assert.Equal(0, s.Count);
        Assert.Null(Read(Att(new { type = "agent_listing_delta", isInitial = false, addedTypes = new[] { "a" }, addedLines = new[] { "- a: b" } })));
    }

    // --- allgemein --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Gleiche_Woerter_in_user_Zeilen_oder_unbekannten_Arten_ergeben_nichts()
    {
        Assert.Null(Read("""{"type":"user","message":{"role":"user","content":"> Only the start of this file is shown. <persisted-output>"}}"""));
        Assert.Null(Read(Att(new { type = "task_reminder", content = Persisted })));
        Assert.Null(Read("""{"type":"attachment"}"""));
    }

    [Fact]
    public void Kaputtes_JSON_in_Parse_ergibt_null()
    {
        Assert.Null(StatsLineParser.Parse("{\"parentUuid\":null,\"attachment\":{\"type\":\"nested_m"));
    }

    // --- Vorfilter --------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("hook_success")]
    [InlineData("task_reminder")]
    public void Vorfilter_uebergeht_andere_Arten(string kind)
    {
        Assert.True(StatsHintParser.SkipsAttachment(Att(new { type = kind, content = "x" })));
        Assert.True(StatsHintParser.SkipsAttachment("{\"parentUuid\":\"abc-1\",\"isSidechain\":true,\"attachment\":{\"type\":\"" + kind + "\",\"x\":1}}"));
    }

    [Theory]
    [InlineData("instructions")]
    [InlineData("skill_listing")]
    [InlineData("agent_listing_delta")]
    [InlineData("hook_additional_context")]
    [InlineData("nested_memory")]
    [InlineData("read_truncation_notice")]
    public void Vorfilter_laesst_die_sechs_Arten_durch(string kind)
    {
        Assert.False(StatsHintParser.SkipsAttachment(Att(new { type = kind })));
    }

    [Fact]
    public void Vorfilter_bei_abweichender_Form_false()
    {
        Assert.False(StatsHintParser.SkipsAttachment("{\"parentUuid\":\"a\\\"b\",\"isSidechain\":false,\"attachment\":{\"type\":\"hook_success\"}}"));
        Assert.False(StatsHintParser.SkipsAttachment("{\"isSidechain\":false,\"parentUuid\":null,\"attachment\":{\"type\":\"hook_success\"}}"));
        Assert.False(StatsHintParser.SkipsAttachment("{\"parentUuid\":null,\"isSidechain\":false,\"attachment\":{\"type\":\"hook\\u005fsuccess\"}}"));
        Assert.False(StatsHintParser.SkipsAttachment("{\"type\":\"user\",\"message\":{\"content\":\"attachment\"}}"));
        Assert.False(StatsHintParser.SkipsAttachment(""));
        Assert.False(StatsHintParser.SkipsAttachment("{\"parentUuid\":null,\"isSidechain\":false,\"attachment\":{\"type\":\"\"}}"));
    }
}
