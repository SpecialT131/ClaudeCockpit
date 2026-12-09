// ArchiveEventsTests.cs – Zeilen, Textteile und Ereignisse des Archivs
// Stand: 2026-12-07
using System.Diagnostics;
using System.Text;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveEventsTests
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures", "archive");

    private static readonly string[] JsonlFixtures = ["main.jsonl", "subagent.jsonl", "teammate.jsonl", "workflow-agent.jsonl"];

    /// <summary>Fall = „datei:zeile“ (Zeile 1-basiert) bzw. eine Datei unter tool-results/; jede Ereignisart außer
    /// <see cref="ArchiveEventKind.Result"/>.</summary>
    public static TheoryData<string, ArchiveEventKind> Arten => new()
    {
        { "main.jsonl:1", ArchiveEventKind.Prompt },
        { "main.jsonl:2", ArchiveEventKind.Thinking },
        { "main.jsonl:2", ArchiveEventKind.Text },
        { "main.jsonl:2", ArchiveEventKind.Tool },
        { "main.jsonl:3", ArchiveEventKind.ToolResult },
        { "main.jsonl:4", ArchiveEventKind.FileRead },
        { "main.jsonl:6", ArchiveEventKind.FileChange },
        { "main.jsonl:9", ArchiveEventKind.AgentCall },
        { "main.jsonl:10", ArchiveEventKind.AgentReturn },
        { "main.jsonl:11", ArchiveEventKind.MessageOut },
        { "main.jsonl:12", ArchiveEventKind.MessageIn },
        { "main.jsonl:14", ArchiveEventKind.Rejected },
        { "main.jsonl:15", ArchiveEventKind.Interrupted },
        { "main.jsonl:16", ArchiveEventKind.ApiError },
        { "main.jsonl:17", ArchiveEventKind.Workflow },
        { "main.jsonl:18", ArchiveEventKind.Attachment },
        { "main.jsonl:19", ArchiveEventKind.StandardAttachment },
        { "main.jsonl:20", ArchiveEventKind.LocalCommand },
        { "main.jsonl:21", ArchiveEventKind.LocalCommand },
        { "main.jsonl:23", ArchiveEventKind.Other },
        { "main.jsonl:24", ArchiveEventKind.AgentReturn },
        { "subagent.jsonl:1", ArchiveEventKind.Prompt },
        { "subagent.jsonl:2", ArchiveEventKind.Text },
        { "subagent.jsonl:3", ArchiveEventKind.MessageIn },
        { "teammate.jsonl:1", ArchiveEventKind.MessageIn },
        { "workflow-agent.jsonl:1", ArchiveEventKind.Prompt },
        { "workflow-agent.jsonl:2", ArchiveEventKind.FileChange },
        { "workflow-agent.jsonl:3", ArchiveEventKind.ToolResult },
        { "tool-results/q8w2e4r6t.txt", ArchiveEventKind.ToolOutput },
    };

    [Theory, MemberData(nameof(Arten))]
    public void Jede_Ereignisart_wird_erkannt(string fixture, ArchiveEventKind kind)
    {
        var events = EventsOf(fixture);
        Assert.Contains(kind, events.Select(e => e.Kind));
        Assert.DoesNotContain(ArchiveEventKind.Result, events.Select(e => e.Kind));
    }

    [Fact]
    public void Alle_Arten_ausser_Ergebnis_sind_abgedeckt()
    {
        var covered = Arten.Select(row => (ArchiveEventKind)row[1]).ToHashSet();
        var missing = Enum.GetValues<ArchiveEventKind>().Where(k => k != ArchiveEventKind.Result && !covered.Contains(k));
        Assert.Empty(missing);
    }

    [Fact]
    public void Versatz_und_Laenge_treffen_die_Zeile()
    {
        var text = "\uFEFF{\"a\":\"Grüße\"}\r\n\n{\"b\":\"Maß ∑ 😀\"}\n{\"c\":\"ohne Zeilenende ä\"}";
        var bytes = Encoding.UTF8.GetBytes(text);
        using var s = new MemoryStream(bytes);
        var lines = ArchiveLineReader.Read(s).ToList();

        Assert.Equal([1, 3, 4], lines.Select(l => l.LineNo));
        Assert.Equal(["{\"a\":\"Grüße\"}", "{\"b\":\"Maß ∑ 😀\"}", "{\"c\":\"ohne Zeilenende ä\"}"], lines.Select(l => l.Json));
        Assert.Equal(3, lines[0].Offset);                                  // hinter dem BOM
        Assert.Equal(Encoding.UTF8.GetByteCount("{\"a\":\"Grüße\"}"), lines[0].Length);   // ohne \r\n
        foreach (var l in lines) Assert.Equal(l.Json, ArchiveLineReader.ReadAt(s, l.Offset, l.Length));
    }

    [Fact]
    public void Letzte_Zeile_ohne_Zeilenende_wird_geliefert()
    {
        using var s = new MemoryStream(Encoding.UTF8.GetBytes("{\"x\":1}\n{\"y\":2}"));
        var lines = ArchiveLineReader.Read(s).ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal("{\"y\":2}", lines[1].Json);
        Assert.Equal(8, lines[1].Offset);
        Assert.Equal(7, lines[1].Length);
    }

    [Fact]
    public void Api_request_Zeilen_haben_keinen_Text()
    {
        foreach (var type in new[] { "api-request", "api-request-blob", "api-request-shape" })
        {
            var json = $$"""{"type":"{{type}}","message":{"content":[{"type":"text","text":"Systemprompt mit vielen Wörtern"}]},"body":"noch ein langer Text ohne Bedeutung"}""";
            Assert.Empty(ArchiveText.Parts(json));
            Assert.Empty(ArchiveEvents.FromLine(new RawLine(1, 0, json.Length, json), false));
        }
        Assert.Empty(EventsOf("main.jsonl:22"));
    }

    [Fact]
    public void Base64_signature_und_Bilder_fehlen_im_Text()
    {
        var b64 = string.Concat(Enumerable.Repeat("QUJDREVGR0hJSktMTU5PUA==", 10));     // 240 Zeichen
        var shortB64 = "QUJDREVGR0hJSktMTU5PUA==";                                      // unter 200: bleibt
        var longWords = string.Concat(Enumerable.Repeat("Langer Text mit Leerzeichen ", 10));
        var json = $$$"""
            {"type":"user","message":{"content":[
              {"type":"text","text":"Sieh dir das Bild an."},
              {"type":"image","source":{"type":"base64","media_type":"image/png","data":"{{{b64}}}"}},
              {"type":"thinking","thinking":"Überlegung","signature":"geheimeSignaturDieNieImIndexSteht"},
              {"type":"tool_result","tool_use_id":"toolu_b1","content":[{"type":"text","text":"Ergebnis"},{"type":"image","source":{"type":"base64","data":"{{{b64}}}"}}]},
              {"type":"tool_use","id":"toolu_b2","name":"Upload","input":{"blob":"{{{b64}}}","kurz":"{{{shortB64}}}","lang":"{{{longWords}}}"}}
            ]}}
            """.ReplaceLineEndings("");
        var index = ArchiveText.IndexText(ArchiveText.Parts(json));

        Assert.DoesNotContain(b64[..50], index);
        Assert.DoesNotContain("geheimeSignatur", index);
        Assert.DoesNotContain("image/png", index);
        Assert.Contains("Sieh dir das Bild an.", index);
        Assert.Contains("Überlegung", index);
        Assert.Contains("Ergebnis", index);
        Assert.Contains(shortB64, index);
        Assert.Contains(longWords, index);
    }

    [Fact]
    public void Backslash_wird_zu_Schraegstrich()
    {
        var line = LineOf("main.jsonl", 1);
        var parts = ArchiveText.Parts(line.Json);
        Assert.Contains(parts, p => p.Text.Contains("C:/Projekte/Demo/Lader.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(parts, p => p.Text.Contains('\\'));
        // Die Ereignisse zeigen den Text, wie Claude ihn schrieb.
        Assert.Contains(@"C:\Projekte\Demo\Lader.cs", ArchiveEvents.FromLine(line, false).Single().Text);
    }

    [Fact]
    public void Index_Text_ist_die_Verkettung_der_Ereignistexte()
    {
        foreach (var name in JsonlFixtures)
        {
            foreach (var line in ReadFixture(name))
            {
                var parts = ArchiveText.Parts(line.Json);
                var index = ArchiveText.IndexText(parts);
                Assert.Equal(string.Join("\n", parts.Select(p => p.Text)), index);

                var events = ArchiveEvents.FromLine(line, name != "main.jsonl");
                var blocks = events.Select(e => e.Block).ToHashSet();
                foreach (var part in parts)
                    Assert.True(blocks.Contains(part.Block), $"{name}:{line.LineNo}: Teil in Block {part.Block} ohne Ereignis");
                foreach (var e in events.Where(e => e.Kind is ArchiveEventKind.Text or ArchiveEventKind.Thinking
                             or ArchiveEventKind.Prompt or ArchiveEventKind.ToolResult or ArchiveEventKind.MessageIn
                             or ArchiveEventKind.AgentCall or ArchiveEventKind.ApiError))
                    Assert.Contains(e.Text.Replace('\\', '/'), index);
            }
        }
    }

    [Fact]
    public void Mehrere_teammate_messages_ergeben_mehrere_Ereignisse()
    {
        var events = EventsOf("teammate.jsonl:3");
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal(ArchiveEventKind.MessageIn, e.Kind));
        Assert.Equal(["beta", "team-lead"], events.Select(e => e.Counterpart));
        Assert.Equal(["Gruß", "Zusatz"], events.Select(e => e.Title));
        Assert.Equal(["Hallo alpha, hier beta.", "Bitte auch Neu.md prüfen."], events.Select(e => e.Text));
        Assert.All(events, e => Assert.Equal(DateTimeOffset.Parse("2026-11-01T09:01:30Z"), e.Time));
    }

    [Fact]
    public void Lead_Nachricht_wird_erkannt()
    {
        var events = EventsOf("main.jsonl:12");
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal(ArchiveEventKind.MessageIn, e.Kind));
        Assert.Equal(["alpha", "beta"], events.Select(e => e.Counterpart));
        Assert.Equal(["Fertig mit Neu.md.", "Wo liegt die Konfiguration?"], events.Select(e => e.Text));
    }

    [Fact]
    public void Gesendete_Nachricht_und_Agentenaufruf_nennen_das_Gegenueber()
    {
        var send = EventsOf("main.jsonl:11").Single();
        Assert.Equal(("alpha", "Zusatzauftrag", "Bitte auch Neu.md prüfen.", "toolu_m06"), (send.Counterpart, send.Title, send.Text, send.ToolUseId));
        var call = EventsOf("main.jsonl:9").Single();
        Assert.Equal(("pruefer", "Lader prüfen", "toolu_m05"), (call.Counterpart, call.Title, call.ToolUseId));
        var back = EventsOf("main.jsonl:10").Single();
        Assert.Equal(("pruefer", "toolu_m05", "Der Lader ist in Ordnung."), (back.Counterpart, back.ToolUseId, back.Text));
        var notified = EventsOf("main.jsonl:24").Single();
        Assert.Equal(("toolu_m10", "Drei Fundstellen gefunden."), (notified.ToolUseId, notified.Text));
    }

    [Fact]
    public void Workflow_Agent_ohne_toolUseResult_bekommt_Diff_aus_Eingaben()
    {
        var edit = EventsOf("workflow-agent.jsonl:2").Single();
        Assert.Equal(ArchiveEventKind.FileChange, edit.Kind);
        Assert.Equal(@"C:\Projekte\Demo\Zaehler.cs", edit.Path);
        Assert.Equal("toolu_w01", edit.ToolUseId);
        Assert.NotNull(edit.Diff);
        Assert.Contains(edit.Diff, d => d is { Op: "-", Text: "int zaehler = 0;" });
        Assert.Contains(edit.Diff, d => d is { Op: "+", Text: "int zaehler = 1;" });
        Assert.Contains(edit.Diff, d => d is { Op: " ", Text: "int rest = 1;" });

        var result = EventsOf("workflow-agent.jsonl:3").Single();
        Assert.Equal((ArchiveEventKind.ToolResult, "toolu_w01"), (result.Kind, result.ToolUseId));
        Assert.Null(result.Diff);

        var write = EventsOf("workflow-agent.jsonl:4").Single();
        Assert.Equal((ArchiveEventKind.FileChange, 1), (write.Kind, write.Line));
        Assert.Equal(["+", "+"], write.Diff!.Select(d => d.Op));

        // Mit toolUseResult: Diff aus structuredPatch, Zeile = erste geänderte.
        var patched = EventsOf("main.jsonl:7").Single();
        Assert.Equal((ArchiveEventKind.ToolResult, 14), (patched.Kind, patched.Line));
        Assert.Equal(["@", " ", " ", "-", "+"], patched.Diff!.Select(d => d.Op));
    }

    [Fact]
    public void Zeilen_aus_structuredPatch_stehen_im_Text()
    {
        var index = ArchiveText.IndexText(ArchiveText.Parts(LineOf("main.jsonl", 7).Json));
        Assert.Contains("Kontextzeile Zwiebelmuster", index);
        Assert.DoesNotContain("Wortschatzkiste", index);                         // originalFile bleibt draußen
    }

    [Fact]
    public void Lesen_Datei_und_Zeile()
    {
        var read = EventsOf("main.jsonl:4").Single();
        Assert.Equal((@"C:\Projekte\Demo\Lader.cs", 10, "Read"), (read.Path, read.Line, read.Title));
    }

    [Fact]
    public void Ausgelagerte_Ausgabe_nennt_ihre_Datei()
    {
        var result = EventsOf("main.jsonl:25").Single();
        Assert.Equal((ArchiveEventKind.ToolResult, "toolu_m11"), (result.Kind, result.ToolUseId));
        Assert.EndsWith(@"\tool-results\q8w2e4r6t.txt", result.Path);

        var rel = @"C--Projekte-Demo\5e1d0c2b-aaaa-4bbb-8ccc-000000000001\tool-results\q8w2e4r6t.txt";
        var output = ArchiveEvents.FromToolOutputFile(rel, "Ganz unten steht das Wort Zwiebelkuchen.");
        Assert.Equal((ArchiveEventKind.ToolOutput, rel, "q8w2e4r6t.txt"), (output.Kind, output.Path, output.Title));
        Assert.Equal("Ganz unten steht das Wort Zwiebelkuchen.", output.Text);
        Assert.Equal(["Ganz unten steht das Wort Zwiebelkuchen."], ArchiveText.FileParts(@"Ganz unten steht das Wort Zwiebelkuchen.").Select(p => p.Text));
        Assert.Equal(["a/b"], ArchiveText.FileParts(@"a\b").Select(p => p.Text));
    }

    [Fact]
    public void Abgelehnt_und_unterbrochen_tragen_die_Kennung()
    {
        var rejected = EventsOf("main.jsonl:14").Single();
        Assert.Equal((ArchiveEventKind.Rejected, "toolu_m07", true), (rejected.Kind, rejected.ToolUseId, rejected.IsError));
        Assert.Equal(ArchiveEventKind.Interrupted, EventsOf("main.jsonl:15").Single().Kind);
    }

    [Fact]
    public void Riesige_Zeile_wird_gelesen()                                   // 5 MB tool_result, < 1 s
    {
        var big = string.Concat(Enumerable.Repeat("Zeile mit Inhalt äöü 0123456789\\n", 160_000)) + "Ende-Marke";
        var json = "{\"type\":\"user\",\"message\":{\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"toolu_g1\",\"content\":\"" + big + "\"}]}}";
        var bytes = Encoding.UTF8.GetBytes(json + "\n");
        Assert.True(bytes.Length > 5_000_000);
        using var s = new MemoryStream(bytes);

        var watch = Stopwatch.StartNew();
        var line = ArchiveLineReader.Read(s).Single();
        var events = ArchiveEvents.FromLine(line, true);
        var index = ArchiveText.IndexText(ArchiveText.Parts(line.Json));
        watch.Stop();

        Assert.Equal(json, line.Json);
        Assert.EndsWith("Ende-Marke", events.Single().Text);
        Assert.EndsWith("Ende-Marke", index);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"Dauer {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public void Kaputte_Zeile_ergibt_Sonstiges_ohne_Wurf()
    {
        foreach (var raw in new[] { "{\"type\":\"user\",\"message\":{\"content\":\"halb", "[1,2,3]", "nur Text C:\\x" })
        {
            var line = new RawLine(7, 100, raw.Length, raw);
            var e = ArchiveEvents.FromLine(line, false).Single();
            Assert.Equal((ArchiveEventKind.Other, raw, 7, 100L, 0), (e.Kind, e.Text, e.LineNo, e.Offset, e.Block));
            Assert.Equal([raw.Replace('\\', '/')], ArchiveText.Parts(raw).Select(p => p.Text));
        }
        // Einsames Ersatzzeichen als Escape: ersetzend gelesen, kein Wurf.
        var lone = "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"halbes \\ud83d Paar\"}]}}";
        Assert.Equal("halbes \uFFFD Paar", ArchiveEvents.FromLine(new RawLine(1, 0, lone.Length, lone), false).Single().Text);
        Assert.Equal(["halbes \uFFFD Paar"], ArchiveText.Parts(lone).Select(p => p.Text));
        Assert.Empty(ArchiveEvents.FromLine(new RawLine(1, 0, 0, ""), false));
        Assert.Empty(ArchiveText.Parts("  "));
    }

    [Fact]
    public void Ereignistitel_englisch()
    {
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal("You", EventsOf("main.jsonl:1").Single().Title);
        Assert.Equal("Prompt", EventsOf("subagent.jsonl:1").Single().Title);          // im Agentenprotokoll „Auftrag“
        Assert.Equal("API error", EventsOf("main.jsonl:16").Single().Title);
        Assert.Equal("interrupted", EventsOf("main.jsonl:15").Single().Title);
        Assert.Equal("rejected", EventsOf("main.jsonl:14").Single().Title);
        Assert.Equal("zukunfts-zeile", EventsOf("main.jsonl:23").Single().Title);     // Titel aus Claudes Daten (type) bleibt
        Assert.Equal("hook_success", EventsOf("main.jsonl:18").Single().Title);

        var broken = ArchiveEvents.FromLine(new RawLine(7, 0, 4, "halb"), false).Single();
        Assert.Equal("Other", broken.Title);

        var unknown = """{"note":"Ein Text ohne Typ, lang genug für den Index."}""";
        var anyType = ArchiveEvents.FromLine(new RawLine(1, 0, unknown.Length, unknown), false);
        Assert.All(anyType, e => Assert.Equal("unknown", e.Title));
        var untyped = """{"type":"assistant","message":{"content":[{"text":"Ein Block ohne Art, lang genug für den Index."}]}}""";
        Assert.All(ArchiveEvents.FromLine(new RawLine(1, 0, untyped.Length, untyped), false), e => Assert.Equal("Block", e.Title));
    }

    [Fact]
    public void Titel_aus_Claudes_Daten_bleiben_unter_Englisch_unveraendert()
    {
        var de = EventsOf("main.jsonl:2").Concat(EventsOf("main.jsonl:9")).Concat(EventsOf("main.jsonl:11")).Select(e => e.Title).ToList();
        using var _ = UiText.Use(UiLanguage.En);
        var en = EventsOf("main.jsonl:2").Concat(EventsOf("main.jsonl:9")).Concat(EventsOf("main.jsonl:11")).Select(e => e.Title).ToList();
        Assert.Contains("Bash", en);                  // Werkzeugname
        Assert.Contains("Lader prüfen", en);          // description des Agent-Aufrufs
        Assert.Equal(de.Where(t => t is not ("Text" or "Überlegung")), en.Where(t => t is not ("Text" or "Thinking")));
    }

    [Fact]
    public void Unbekannter_Typ_mit_Text_ist_Sonstiges()
    {
        var e = EventsOf("main.jsonl:23").Single();
        Assert.Equal((ArchiveEventKind.Other, "zukunfts-zeile"), (e.Kind, e.Title));
        var parts = ArchiveText.Parts(LineOf("main.jsonl", 23).Json).Select(p => p.Text).ToList();
        Assert.Equal(["Ein neuer Zeilentyp mit genug Text für den Index."], parts);   // kurz, Kennungen und Zeitstempel fehlen

        var quiet = """{"type":"permission-mode","permissionMode":"default","sessionId":"5e1d0c2b-aaaa-4bbb-8ccc-000000000001"}""";
        Assert.Empty(ArchiveText.Parts(quiet));
        Assert.Empty(ArchiveEvents.FromLine(new RawLine(1, 0, quiet.Length, quiet), false));
    }

    [Fact]
    public void Standard_Anhang_wird_als_solcher_erkannt()
    {
        foreach (var type in new[] { "instructions", "skill_listing", "agent_listing_delta", "mcp_instructions_delta",
                     "session_context", "deferred_tools_record", "hook_additional_context", "prompt_snapshot" })
            Assert.True(ArchiveText.IsStandardAttachment(type), type);
        foreach (var type in new[] { "hook_success", "edited_text_file", "queued_command", "structured_output", "", null })
            Assert.False(ArchiveText.IsStandardAttachment(type), type ?? "null");

        Assert.Equal(("instructions", ArchiveEventKind.StandardAttachment), (EventsOf("main.jsonl:19").Single().Title, EventsOf("main.jsonl:19").Single().Kind));
        Assert.Equal(("hook_success", ArchiveEventKind.Attachment), (EventsOf("main.jsonl:18").Single().Title, EventsOf("main.jsonl:18").Single().Kind));
    }

    [Fact]
    public void Auftrag_heisst_im_Agentenprotokoll_anders_als_in_der_Hauptsitzung()
    {
        var main = EventsOf("main.jsonl:1").Single();
        var agent = EventsOf("subagent.jsonl:1").Single();
        Assert.Equal(("Du", "Auftrag"), (main.Title, agent.Title));
        Assert.Equal(DateTimeOffset.Parse("2026-11-01T09:00:00Z"), main.Time);
    }

    [Fact]
    public void Zaehler_der_Aenderung_sind_ungekuerzt()
    {
        // Write mit 1000 Zeilen: Der Diff ist auf DiffBuilder.MaxLines gekürzt, die Zähler nicht.
        var content = string.Join("\n", Enumerable.Range(1, 1000).Select(i => $"Zeile {i}")) + "\n";
        var write = One(ArchiveTree.ToolUse("w", "Write", new { file_path = @"C:\P\Gross.md", content }, "2026-11-01T09:00:00Z"));
        Assert.Equal(DiffBuilder.MaxLines, write.Diff!.Count);
        Assert.Equal((1000, 0), (write.Added, write.Removed));

        // Edit aus den Eingaben: gleicher Anfang und gleiches Ende zählen nicht.
        var old = "kopf\n" + string.Join("\n", Enumerable.Range(1, 350).Select(i => $"alt {i}")) + "\nfuss";
        var neu = "kopf\n" + string.Join("\n", Enumerable.Range(1, 420).Select(i => $"neu {i}")) + "\nfuss";
        var edit = One(ArchiveTree.ToolUse("e", "Edit", new { file_path = @"C:\P\x.cs", old_string = old, new_string = neu }, "2026-11-01T09:00:01Z"));
        Assert.Equal(DiffBuilder.MaxLines, edit.Diff!.Count);
        Assert.Equal((420, 350), (edit.Added, edit.Removed));

        var notebook = One(ArchiveTree.ToolUse("n", "NotebookEdit", new { notebook_path = @"C:\P\a.ipynb", new_source = "a\nb\nc" }, "2026-11-01T09:00:02Z"));
        Assert.Equal((3, 0), (notebook.Added, notebook.Removed));

        // Ergebnis mit structuredPatch über zwei Abschnitte: 400 + 1 „+“, 250 + 1 „-“, Kontext zählt nicht.
        var first = new List<string> { " kontext" };
        first.AddRange(Enumerable.Range(1, 250).Select(i => $"-alt {i}"));
        first.AddRange(Enumerable.Range(1, 400).Select(i => $"+neu {i}\r"));
        first.Add(" ende");
        var patch = new object[]
        {
            new { oldStart = 1, oldLines = 252, newStart = 1, newLines = 402, lines = first },
            new { oldStart = 900, oldLines = 1, newStart = 1050, newLines = 1, lines = new[] { "-zwei", "+eins" } },
        };
        var result = One(ArchiveTree.ToolResult("e", "ok", new { filePath = @"C:\P\x.cs", structuredPatch = patch }, "2026-11-01T09:00:03Z"));
        Assert.Equal(ArchiveEventKind.ToolResult, result.Kind);
        Assert.Equal((401, 251), (result.Added, result.Removed));

        Assert.All(EventsOf("main.jsonl:2"), e => Assert.Equal((0, 0), (e.Added, e.Removed)));   // andere Arten: 0
        var small = EventsOf("main.jsonl:6").Single();                                           // Edit eine Zeile
        Assert.Equal((1, 1), (small.Added, small.Removed));
    }

    // --- Hilfen ---

    private static ArchiveEvent One(string json) => ArchiveEvents.FromLine(new RawLine(1, 0, json.Length, json), true).Single();

    private static IReadOnlyList<ArchiveEvent> EventsOf(string fixture)
    {
        if (fixture.EndsWith(".txt", StringComparison.Ordinal))
        {
            var path = Path.Combine(FixtureDir, fixture.Replace('/', Path.DirectorySeparatorChar));
            return [ArchiveEvents.FromToolOutputFile(fixture.Replace('/', '\\'), File.ReadAllText(path))];
        }
        var colon = fixture.LastIndexOf(':');
        var name = fixture[..colon];
        var line = LineOf(name, int.Parse(fixture[(colon + 1)..]));
        return ArchiveEvents.FromLine(line, name != "main.jsonl");
    }

    private static RawLine LineOf(string name, int lineNo) => ReadFixture(name).Single(l => l.LineNo == lineNo);

    private static List<RawLine> ReadFixture(string name)
    {
        using var s = new FileStream(Path.Combine(FixtureDir, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return ArchiveLineReader.Read(s).ToList();
    }
}
