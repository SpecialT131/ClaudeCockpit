// ArchiveStrandTests.cs – Strang eines Agenten aus Ereignissen: Werkzeug und Ergebnis zusammen, ausgelagerte Ausgaben,
//                         Ergebnis des Agenten, Dateiliste mit exakten Zählern
// Stand: 2026-12-07
using System.Text;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveStrandTests
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures", "archive");
    private static readonly IReadOnlyDictionary<string, string> NoLinks = new Dictionary<string, string>();

    [Fact]
    public void Werkzeug_und_Ergebnis_werden_ein_Eintrag()
    {
        var events = Events("main.jsonl", isAgent: false);
        var links = new Dictionary<string, string> { ["toolu_m05"] = "s/a0123456789abcdef" };
        var items = ArchiveStrand.Build(events, links, isAgentTranscript: false);

        Assert.Equal(Enumerable.Range(0, items.Count), items.Select(i => i.Id));

        var bash = Assert.Single(items, i => i.Kind == ArchiveEventKind.Tool && i.Title == "Bash" && i.Detail!.Contains("git log"));
        Assert.Equal("abc1234 Lader vereinfacht", bash.Output);
        Assert.False(bash.IsError);
        Assert.Equal([ArchiveEventKind.Tool, ArchiveEventKind.ToolResult], bash.Events.Select(e => events[e].Kind));
        Assert.Equal(DateTimeOffset.Parse("2026-11-01T09:00:02Z"), bash.Time);

        var edit = Assert.Single(items, i => i.Kind == ArchiveEventKind.FileChange && i.Title == "Edit");
        Assert.Equal(@"C:\Projekte\Demo\Lader.cs", edit.Path);
        Assert.Equal("@@ -12,3 +12,3 @@", edit.Diff![0].Text);          // structuredPatch geht vor den Eingaben
        Assert.Equal(14, edit.Line);
        Assert.Equal(2, edit.Events.Count);

        var write = Assert.Single(items, i => i.Kind == ArchiveEventKind.FileChange && i.Title == "Write");
        Assert.Equal(["+"], write.Diff!.Select(d => d.Op).Distinct());     // ohne Ergebnis: Diff aus den Eingaben
        Assert.Single(write.Events);

        var rejected = Assert.Single(items, i => i.Kind == ArchiveEventKind.Rejected);
        Assert.Equal("Bash", rejected.Title);                              // abgelehntes Werkzeug: ein Eintrag
        Assert.True(rejected.IsError);
        Assert.Contains("rm -rf build", rejected.Detail);
        Assert.Equal(2, rejected.Events.Count);

        var call = Assert.Single(items, i => i.Kind == ArchiveEventKind.AgentCall);
        Assert.Equal("s/a0123456789abcdef", call.CounterpartKey);
        Assert.Equal("pruefer", call.Counterpart);
        var back = Assert.Single(items, i => i.Kind == ArchiveEventKind.AgentReturn && i.Events.Any(e => events[e].ToolUseId == "toolu_m05"));
        Assert.Equal("s/a0123456789abcdef", back.CounterpartKey);         // Ergebnis eines Agenten bleibt eigener Eintrag
        Assert.True(back.Id > call.Id);

        var message = Assert.Single(items, i => i.Kind == ArchiveEventKind.MessageOut);
        Assert.Equal("alpha", message.Counterpart);
        Assert.Equal(2, items.Count(i => i.Kind == ArchiveEventKind.MessageIn));

        // Jedes Ereignis gehört zu genau einem Eintrag (jede Fundstelle hat ihren Eintrag), in Reihenfolge.
        var all = items.SelectMany(i => i.Events).ToList();
        Assert.Equal(Enumerable.Range(0, events.Count), all.Order());
        Assert.All(items, i => Assert.Equal(i.Events.Order(), i.Events));
        Assert.DoesNotContain(items, i => i.Kind == ArchiveEventKind.Result);   // Hauptsitzung: kein Ergebnis
    }


    [Fact]
    public void Eigener_Titel_nur_ohne_Aufruf()
    {
        var items = ArchiveStrand.Build(Events("main.jsonl", isAgent: false), NoLinks, isAgentTranscript: false);

        var interrupted = Assert.Single(items, i => i.Kind == ArchiveEventKind.Interrupted && i.Title == "unterbrochen");
        Assert.True(interrupted.OwnTitle);                                 // Unterbrechung ohne Aufruf: fester Titel

        var rejected = Assert.Single(items, i => i.Kind == ArchiveEventKind.Rejected);
        Assert.Equal("Bash", rejected.Title);                              // abgelehntes Werkzeug: Titel = Werkzeugname
        Assert.False(rejected.OwnTitle);

        Assert.All(items.Where(i => i.Kind is not (ArchiveEventKind.Rejected or ArchiveEventKind.Interrupted)),
            i => Assert.False(i.OwnTitle));

        using var _ = UiText.Use(UiLanguage.En);
        var en = ArchiveStrand.Build(Events("main.jsonl", isAgent: false), NoLinks, isAgentTranscript: false);
        Assert.True(Assert.Single(en, i => i.Kind == ArchiveEventKind.Interrupted && i.Title == "interrupted").OwnTitle);
        Assert.Equal("Bash", Assert.Single(en, i => i.Kind == ArchiveEventKind.Rejected).Title);
    }

    [Fact]
    public void Ergebnistitel_folgt_der_Sprache()
    {
        var events = Events("subagent.jsonl", isAgent: true);
        Assert.Equal("Ergebnis", Assert.Single(ArchiveStrand.Build(events, NoLinks, isAgentTranscript: true), i => i.Kind == ArchiveEventKind.Result).Title);
        using var _ = UiText.Use(UiLanguage.En);
        var en = ArchiveStrand.Build(Events("subagent.jsonl", isAgent: true), NoLinks, isAgentTranscript: true);
        var result = Assert.Single(en, i => i.Kind == ArchiveEventKind.Result);
        Assert.Equal("Result", result.Title);
        Assert.False(result.OwnTitle);
        Assert.Equal("Result", ArchiveStrand.ResultTitle);
    }
    [Fact]
    public void Letzter_Text_eines_Agenten_wird_Ergebnis()
    {
        var events = Events("workflow-agent.jsonl", isAgent: true)
            .Concat(Events("subagent.jsonl", isAgent: true)).ToList();
        var items = ArchiveStrand.Build(events, NoLinks, isAgentTranscript: true);

        var result = Assert.Single(items, i => i.Kind == ArchiveEventKind.Result);
        Assert.Equal("Der Lader ist in Ordnung.", result.Text);
        Assert.Equal("Ergebnis", result.Title);
        Assert.DoesNotContain(items, i => i.Kind == ArchiveEventKind.Text);   // der einzige Text wurde zum Ergebnis
    }

    [Fact]
    public void Ausgelagerte_Ausgabe_wird_dem_Werkzeug_zugeordnet()
    {
        using var t = new ArchiveTree();
        var line25 = File.ReadLines(Path.Combine(FixtureDir, "main.jsonl")).ElementAt(24);
        t.Main(
            ArchiveTree.User("Zeig alles.", "2026-11-01T09:01:24Z"),
            ArchiveTree.ToolUse("toolu_m11", "Bash", new { command = "type gross.txt" }, "2026-11-01T09:01:24Z"),
            line25);
        var output = File.ReadAllText(Path.Combine(FixtureDir, "tool-results", "q8w2e4r6t.txt"));
        t.Write(@"tool-results\q8w2e4r6t.txt", output);
        t.Write(@"tool-results\verwaist.txt", "Niemand verweist auf mich.");

        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);
        var sourced = ArchiveStrand.ReadEvents(t.Source, s, s.Agents[0]);
        var outputRel = $@"{ArchiveTree.Project}\{ArchiveTree.Session}\tool-results\q8w2e4r6t.txt";
        var file = Assert.Single(sourced, e => e.Event.Kind == ArchiveEventKind.ToolOutput);
        Assert.Equal(outputRel, file.FileRel);
        Assert.Equal(outputRel, file.Event.Path);
        Assert.All(sourced.Where(e => e.Event.Kind != ArchiveEventKind.ToolOutput), e => Assert.Equal(t.MainRel, e.FileRel));

        var events = sourced.Select(e => e.Event).ToList();
        var items = ArchiveStrand.Build(events, NoLinks, isAgentTranscript: false);
        var bash = Assert.Single(items, i => i.Kind == ArchiveEventKind.Tool);
        Assert.Contains("Zwiebelkuchen", bash.Output);                     // ganze Ausgabe statt der Vorschau
        Assert.Equal([ArchiveEventKind.Tool, ArchiveEventKind.ToolResult, ArchiveEventKind.ToolOutput],
            bash.Events.Select(e => events[e].Kind));
        Assert.Null(bash.Path);

        // Eine ausgelagerte Ausgabe ohne Verweis bleibt ein eigener Eintrag (nichts geht verloren).
        var orphan = ArchiveEvents.FromToolOutputFile(@"p\s\tool-results\verwaist.txt", "Niemand verweist auf mich.");
        var withOrphan = ArchiveStrand.Build([.. events, orphan], NoLinks, false);
        var single = Assert.Single(withOrphan, i => i.Kind == ArchiveEventKind.ToolOutput);
        Assert.Equal("verwaist.txt", single.Title);
        Assert.Equal("Niemand verweist auf mich.", single.Text);
    }

    [Fact]
    public void Dateiliste_zaehlt_Aenderungen_und_trennt_gelesene()
    {
        var lines = new[]
        {
            ArchiveTree.ToolUse("r1", "Read", new { file_path = @"C:\P\Lader.cs" }, "2026-11-01T09:00:00Z"),
            ArchiveTree.ToolResult("r1", "inhalt", null, "2026-11-01T09:00:01Z"),
            ArchiveTree.ToolUse("e1", "Edit", new { file_path = @"C:\P\Lader.cs", old_string = "a", new_string = "b\nc" }, "2026-11-01T09:00:02Z"),
            ArchiveTree.ToolUse("w1", "Write", new { file_path = @"C:\P\Neu.md", content = "eins\nzwei\n" }, "2026-11-01T09:00:03Z"),
            ArchiveTree.ToolUse("e2", "Edit", new { file_path = "C:/P/lader.cs", old_string = "x\ny", new_string = "z" }, "2026-11-01T09:00:04Z"),
            ArchiveTree.ToolUse("r2", "Read", new { file_path = @"C:\P\Nur.cs", offset = 5 }, "2026-11-01T09:00:05Z"),
            ArchiveTree.ToolUse("e3", "Edit", new { file_path = @"C:\P\Fehl.cs", old_string = "q", new_string = "r" }, "2026-11-01T09:00:06Z"),
            ArchiveTree.ToolError("e3", "String to replace not found in file.", "2026-11-01T09:00:07Z"),
        };
        var events = FromLines(lines, isAgent: true);
        var items = ArchiveStrand.Build(events, NoLinks, true);
        var files = ArchiveStrand.Files(items);

        Assert.Equal([@"C:\P\Lader.cs", @"C:\P\Neu.md", @"C:\P\Nur.cs"], files.Select(f => f.Path));
        var lader = files[0];
        Assert.False(lader.OnlyRead);
        Assert.Equal(3, lader.Added);                                      // b, c; z
        Assert.Equal(3, lader.Removed);                                    // a; x, y
        Assert.Equal(2, lader.ChangeItems.Count);                          // beide Edits, nicht das Read
        Assert.All(lader.ChangeItems, id => Assert.Equal(ArchiveEventKind.FileChange, items[id].Kind));
        Assert.Equal((2, 0), (files[1].Added, files[1].Removed));
        Assert.True(files[2].OnlyRead);
        Assert.Equal([items.Single(i => i.Path == @"C:\P\Nur.cs").Id], files[2].ChangeItems);
        Assert.DoesNotContain(files, f => f.Path.EndsWith("Fehl.cs", StringComparison.Ordinal));   // fehlgeschlagen: nicht geändert
    }

    [Fact]
    public void Grosse_Aenderungen_zaehlen_exakt()
    {
        // +n −m aus den ungekürzten Zählern, nicht aus dem auf DiffBuilder.MaxLines gekürzten Diff.
        var content = string.Join("\n", Enumerable.Range(1, 1000).Select(i => $"Zeile {i}"));
        var lines = new List<string> { " kontext" };
        lines.AddRange(Enumerable.Range(1, 250).Select(i => $"-alt {i}"));
        lines.AddRange(Enumerable.Range(1, 400).Select(i => $"+neu {i}"));
        var patch = new[] { new { oldStart = 1, oldLines = 251, newStart = 1, newLines = 401, lines } };
        var events = FromLines(
        [
            ArchiveTree.ToolUse("w1", "Write", new { file_path = @"C:\P\Gross.md", content }, "2026-11-01T09:00:00Z"),
            ArchiveTree.ToolUse("e1", "Edit", new { file_path = @"C:\P\Lader.cs", old_string = "a", new_string = "b" }, "2026-11-01T09:00:01Z"),
            ArchiveTree.ToolResult("e1", "ok", new { filePath = @"C:\P\Lader.cs", structuredPatch = patch }, "2026-11-01T09:00:02Z"),
        ], isAgent: true);
        var items = ArchiveStrand.Build(events, NoLinks, true);

        var write = Assert.Single(items, i => i.Title == "Write");
        Assert.Equal(DiffBuilder.MaxLines, write.Diff!.Count);
        Assert.Equal((1000, 0), (write.Added, write.Removed));
        var edit = Assert.Single(items, i => i.Title == "Edit");
        Assert.Equal((400, 250), (edit.Added, edit.Removed));            // aus structuredPatch, nicht aus den Eingaben (1/1)

        var files = ArchiveStrand.Files(items);
        Assert.Equal((1000, 0), (files[0].Added, files[0].Removed));
        Assert.Equal((400, 250), (files[1].Added, files[1].Removed));
    }

    private static List<ArchiveEvent> Events(string fixture, bool isAgent)
    {
        using var stream = File.OpenRead(Path.Combine(FixtureDir, fixture));
        return ArchiveLineReader.Read(stream).SelectMany(l => ArchiveEvents.FromLine(l, isAgent)).ToList();
    }

    private static List<ArchiveEvent> FromLines(IEnumerable<string> lines, bool isAgent)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));
        return ArchiveLineReader.Read(stream).SelectMany(l => ArchiveEvents.FromLine(l, isAgent)).ToList();
    }
}
