// ArchiveStageReviewTests.cs –
//                              Fundstellen in Windows-Pfaden, Pfad des geöffneten Zips, Platz am vorgeschlagenen Ort,
//                              Workflow-Lauf mit Phasen und Agenten, Größe je Ablageort aus der Datenbank
// Stand: 2026-12-03
using System.IO.Compression;
using System.Text.Json;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using Xunit.Abstractions;
using static ClaudeCockpit.Core.Tests.ArchiveTree;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveStageReviewTests(ITestOutputHelper output)
{
    private const string S = ArchiveTree.Session;
    private static readonly string MainKey = $"{S}/main";

    private static JsonElement Json(string? json)
    {
        Assert.NotNull(json);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string FieldText(JsonElement item, string field) =>
        field == "diff"
            ? string.Join("\n", item.GetProperty("diff").EnumerateArray().Select(d => d.GetProperty("text").GetString()))
            : item.GetProperty(field).GetString()!;

    // ── Fundstellen in Pfaden ─────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("src/AgentWindow")]
    [InlineData(@"src\AgentWindow")]
    [InlineData("Placement")]
    public void Fundstellen_in_Windows_Pfaden_sind_markiert_verschieden_und_vollzaehlig(string query)
    {
        using var bed = new IndexBed();
        bed.Tree.Main(
            User("Bitte lesen.", "2026-11-01T09:00:00Z"),
            ToolUse("toolu_r1", "Read", new { file_path = @"C:\Projekte\Demo\src\AgentWindowPlacement.cs" }, "2026-11-01T09:00:01Z"),
            ToolResult("toolu_r1", @"Gelesen: C:\Projekte\Demo\src\AgentWindowPlacement.cs und nochmal C:\Projekte\Demo\src\AgentWindowPlacement.cs", null, "2026-11-01T09:00:02Z"),
            ToolUse("toolu_g1", "Grep", new { pattern = "Placement", path = @"C:\Projekte\Demo\src" }, "2026-11-01T09:00:03Z"),
            ToolResult("toolu_g1", @"C:\Projekte\Demo\src\A.cs:3: Placement hier", null, "2026-11-01T09:00:04Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        var view = Json(requests.Agent(new ArchiveAgentRequest(MainKey, query)));
        var items = view.GetProperty("items").EnumerateArray().ToList();
        var occurrences = view.GetProperty("occurrences").EnumerateArray().ToList();
        Assert.NotEmpty(occurrences);
        Assert.Equal(bed.Index.CountOccurrences(MainKey, ArchiveQuery.Parse(query)), occurrences.Count);   // Abnahme 4
        var spots = new HashSet<(string, int, int)>();
        var wanted = query.Replace('\\', '/');
        foreach (var o in occurrences)
        {
            Assert.Equal(JsonValueKind.String, o.GetProperty("field").ValueKind);
            var field = o.GetProperty("field").GetString()!;
            var at = o.GetProperty("at").GetInt32();
            var item = o.GetProperty("item").GetInt32();
            Assert.True(spots.Add((field, at, item)), $"Stelle doppelt vergeben: {field} {at}");
            var text = FieldText(items[item], field);
            Assert.Equal(wanted, text.Substring(at, o.GetProperty("length").GetInt32()).Replace('\\', '/'), ignoreCase: true);
        }
    }

    // ── Pfad des geöffneten Zips ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void Geoeffnetes_gepacktes_Archiv_nennt_seinen_vollen_Pfad()
    {
        using var zipTree = new ArchiveTree();
        zipTree.Main(User("Packfisch", "2026-10-05T09:00:00Z"));
        using var dir = new TempDir();
        var zip = dir.Combine("ort-b", "gepackt", "archiv-2026-10-01_2026-10-31.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        ZipFile.CreateFromDirectory(zipTree.Root, zip);
        using var packed = PackedArchive.Open(zip, dir.Combine("claude"));
        var requests = new ArchiveRequests(() => []);
        requests.UsePacked(packed);

        var current = Json(requests.PackedList(null)).GetProperty("current");
        Assert.Equal("archiv-2026-10-01_2026-10-31.zip", current.GetProperty("name").GetString());
        Assert.Equal(Path.GetFullPath(zip), current.GetProperty("path").GetString());
        Assert.Equal(Path.GetFullPath(zip), packed.ZipPath);
    }

    // ── Platz am Standardort ──

    [Fact]
    public void Standardort_mit_freiem_Platz_und_Laufwerk()
    {
        const string defaultFolder = @"C:\Users\x\AppData\Local\ClaudeCockpit\archiv";
        var json = Json(ArchiveRequests.Locations(new CockpitConfig(), defaultFolder, null, f => f.StartsWith('C') ? 38_000_000_000 : null,
            _ => false, _ => new ArchivePlaceFacts(1, 1)));
        Assert.False(json.TryGetProperty("suggested", out _));
        var s = json.GetProperty("folder");
        Assert.Equal(defaultFolder, s.GetProperty("folder").GetString());
        Assert.Equal(38_000_000_000, s.GetProperty("freeBytes").GetInt64());
        Assert.Equal("C:", s.GetProperty("drive").GetString());
    }

    // ── Größe je Ablageort aus der Datenbank ──────────────────────────────────────────────────────────

    [Fact]
    public void Groesse_je_Ablageort_aus_der_Datenbank_ohne_Gang_durch_den_Ordner()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Groessenfisch", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        bed.FillFiles();
        // Eine fremde große Datei im Ordner zählt nicht (kein rekursiver Gang).
        File.WriteAllBytes(Path.Combine(bed.Store.Folder, "fremd.bin"), new byte[100_000]);
        var files = (long)bed.Scalar("SELECT coalesce(sum(size), 0) FROM files;")!;
        Assert.True(files > 0);

        var bytes = ArchiveRequests.ArchiveBytes(bed.Store.Folder);
        Assert.Equal(files + bed.Store.DatabaseBytes, bytes);
        using var empty = new TempDir();
        Assert.Equal(0, ArchiveRequests.ArchiveBytes(empty.Root));

        var json = Json(ArchiveRequests.Locations(new CockpitConfig { ArchiveFolder = empty.Root }, empty.Combine("vorschlag"), null, _ => null));
        Assert.Equal(0, json.GetProperty("folder").GetProperty("bytes").GetInt64());
    }

    // ── Workflow-Lauf mit Phasen und Agenten ─────────────────────────────────────────────────────────

    private static JsonElement WorkflowRun(ArchiveTree tree)
    {
        using var bed = new IndexBed(tree);
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);
        var items = Json(requests.Agent(new ArchiveAgentRequest(MainKey, null))).GetProperty("items").EnumerateArray().ToList();
        Assert.All(items.Where(i => i.GetProperty("kind").GetString() != "workflow"),
            i => Assert.Equal(JsonValueKind.Null, i.GetProperty("run").ValueKind));
        return Assert.Single(items, i => i.GetProperty("kind").GetString() == "workflow").GetProperty("run");
    }

    [Fact]
    public void Workflow_Eintrag_traegt_Lauf_mit_Phasen_und_Agenten()
    {
        var run = WorkflowRun(ArchiveTree.Family());
        Assert.Equal("review-branch", run.GetProperty("name").GetString());
        Assert.Equal("wf_r1", run.GetProperty("runId").GetString());
        var phases = run.GetProperty("phases").EnumerateArray().ToList();
        Assert.Equal(["Eins", "Zwei"], phases.Select(p => p.GetProperty("title").GetString()));
        Assert.Equal([$"{S}/w1"], phases[0].GetProperty("agents").EnumerateArray().Select(a => a.GetProperty("key").GetString()));
        Assert.Equal([$"{S}/w2"], phases[1].GetProperty("agents").EnumerateArray().Select(a => a.GetProperty("key").GetString()));
        Assert.Equal("warten", phases[0].GetProperty("agents")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void Workflow_ohne_Phasen_liefert_die_Agenten_ohne_Titel()
    {
        var tree = ArchiveTree.Family();
        tree.Write(@"workflows\wf_r1.json", """{"runId":"wf_r1","workflowName":"review-branch","status":"killed"}""");
        var run = WorkflowRun(tree);
        var phase = Assert.Single(run.GetProperty("phases").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, phase.GetProperty("title").ValueKind);
        Assert.Equal([$"{S}/w1", $"{S}/w2"], phase.GetProperty("agents").EnumerateArray().Select(a => a.GetProperty("key").GetString()).Order());
    }


    [Fact]
    public void Bash_echo_markiert_Befehl_und_Ausgabe()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(
            User("Bitte ausgeben.", "2026-11-01T09:00:00Z"),
            ToolUse("toolu_b1", "Bash", new { command = "echo hello world" }, "2026-11-01T09:00:01Z"),
            ToolResult("toolu_b1", "hello world", null, "2026-11-01T09:00:02Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        var view = Json(requests.Agent(new ArchiveAgentRequest(MainKey, "hello")));
        var occurrences = view.GetProperty("occurrences").EnumerateArray().ToList();
        Assert.Equal(2, occurrences.Count);
        Assert.NotEqual("output", occurrences[0].GetProperty("field").GetString());   // Befehl (Eingabe)
        Assert.Equal("output", occurrences[1].GetProperty("field").GetString());      // Ergebnis
        Assert.Equal(0, occurrences[1].GetProperty("at").GetInt32());
    }

    [Fact]
    public void Phasen_als_Texte_aus_der_Workflow_Datei()
    {
        var tree = ArchiveTree.Family();
        tree.Write(@"workflows\wf_r1.json", """{"runId":"wf_r1","workflowName":"review-branch","status":"killed","phases":["Eins","Zwei"]}""");
        var run = WorkflowRun(tree);
        var phases = run.GetProperty("phases").EnumerateArray().ToList();
        Assert.Equal(["Eins", "Zwei"], phases.Select(p => p.GetProperty("title").GetString()));
        Assert.Equal([$"{S}/w1"], phases[0].GetProperty("agents").EnumerateArray().Select(a => a.GetProperty("key").GetString()));
        Assert.Equal([$"{S}/w2"], phases[1].GetProperty("agents").EnumerateArray().Select(a => a.GetProperty("key").GetString()));
    }

    [Fact]
    public void Locator_je_Eintrag_liefert_dieselben_Stellen_wie_einzeln_und_vergibt_keine_doppelt()
    {
        var item = new StrandItem(0, ArchiveEventKind.Tool, null, "Bash", "echo hello hello", "{\"command\":\"echo hello hello\"}",
            "hello hello", false, null, null, null, null, null, [], 0, 0);
        var locator = new ArchiveRequests.Locator(item,
            [new ArchivePartText("echo hello hello", FromResult: false), new ArchivePartText("hello hello", FromResult: true)]);

        Assert.Equal(("text", 5), locator.Locate(0, 5, 5));
        Assert.Equal(("text", 11), locator.Locate(0, 11, 5));
        Assert.Equal(("output", 0), locator.Locate(1, 0, 5));
        Assert.Equal(("output", 6), locator.Locate(1, 6, 5));
        // Dieselben Stellen wie die Einzelsuche ohne Zwischenspeicher.
        Assert.Equal(("text", 11), ArchiveRequests.Locate(item, "echo hello hello", 11, 5));
        Assert.Equal(("output", 6), ArchiveRequests.Locate(item, "hello hello", 6, 5, fromResult: true));
        // Eine schon vergebene Stelle kommt nicht noch einmal: dasselbe Vorkommen landet im nächsten Feld mit dem Teil.
        Assert.Equal(("detail", 17), locator.Locate(0, 5, 5));
    }

    [Fact]
    public void Viele_Fundstellen_in_grosser_Ausgabe()
    {
        // ≈ 1 MB Ausgabe mit 1000 Vorkommen: Ergebnis prüfen, Zeit nur nennen (kein harter Grenzwert).
        var block = new string('x', 1000);
        var text = string.Concat(Enumerable.Range(0, 1000).Select(i => $"Zeile {i}: Testwort {block}\n"));
        using var bed = new IndexBed();
        bed.Tree.Main(
            User("Tests laufen lassen.", "2026-11-01T09:00:00Z"),
            ToolUse("toolu_t1", "Bash", new { command = "dotnet test" }, "2026-11-01T09:00:01Z"),
            ToolResult("toolu_t1", text, null, "2026-11-01T09:00:02Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);
        requests.Agent(new ArchiveAgentRequest(MainKey, "Testwort"));   // warm (Strang, Cache der Datei)

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var json = requests.Agent(new ArchiveAgentRequest(MainKey, "Testwort"));
        watch.Stop();
        output.WriteLine($"Agent mit 1000 Fundstellen in {text.Length} Zeichen: {watch.ElapsedMilliseconds} ms");

        var occurrences = Json(json).GetProperty("occurrences").EnumerateArray().ToList();
        Assert.Equal(1000, occurrences.Count);
        Assert.All(occurrences, o => Assert.Equal("output", o.GetProperty("field").GetString()));
        Assert.Equal(1000, occurrences.Select(o => o.GetProperty("at").GetInt32()).Distinct().Count());
    }
}
