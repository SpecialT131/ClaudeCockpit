// StatsScannerTests.cs – Zählen eines Projekts in die Statistik stats.db
// Stand: 2026-12-09
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsScannerTests : IDisposable
{
    private const string Proj = "C--Projekt";
    private const string Opus = "claude-opus-5-5";
    private const string Cwd = @"C:\Projekt";
    private const string T = "2026-11-20T10:00:00.000Z";
    private static readonly DateOnly D1 = new(2026, 11, 20);
    private static readonly DateOnly D2 = new(2026, 11, 21);
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly TempDir _tmp = new();
    private readonly StatsStore _store;

    public StatsScannerTests() => _store = StatsStore.Open(StatsPaths.ForTesting(_tmp.Combine("stats")), out _, out _);

    public void Dispose()
    {
        _store.Dispose();
        SqliteConnection.ClearAllPools();
        _tmp.Dispose();
    }

    private string Projects => _tmp.Combine("claude", "projects");
    private string Ablage => _tmp.Combine("ablage");
    private string Claude(params string[] parts) => Path.Combine([Projects, .. parts]);
    private string Copy(params string[] parts) => Path.Combine([Ablage, "sessions", .. parts]);
    private string Zip(string name) => Path.Combine(Ablage, "gepackt", name);

    private static string ClaudeKey(string rel) => "claude:" + rel;

    // ------------------------------------------------------------------ Zeilen

    private static string Answer(string id, long input = 100, long output = 10, long read = 0, string ts = T, bool sidechain = false,
        object[]? content = null) =>
        StatsLines.Assistant(id, Opus, StatsLines.Usage(input, output, read), content, "high", "u-" + id, Cwd, sidechain, ts);

    private static string ToolCall(string id, string toolId, string name, object input, string ts = T) =>
        Answer(id, ts: ts, content: [new { type = "tool_use", id = toolId, name, input }]);

    private static string AgentCall(string id, string toolId, string? type) =>
        ToolCall(id, toolId, "Agent", type is null ? new { prompt = "x" } : new { subagent_type = type, prompt = "x" });

    private static string Result(string toolId, string text) =>
        StatsLines.UserResults(new { type = "tool_result", tool_use_id = toolId, content = text });

    private static string Prompt(string text, string ts = T) =>
        StatsLines.J(new { type = "user", uuid = "p-" + text.Length, timestamp = ts, cwd = Cwd, message = new { role = "user", content = text } });

    private static string Blob(string toolId) => StatsLines.J(new
    {
        type = "api-request-blob", uuid = "b-" + toolId,
        message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = toolId, name = "Bash", input = new { command = "x" } } } },
    });

    private static void Write(string path, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", Utf8);
    }

    private static void Append(string path, params string[] lines) => File.AppendAllText(path, string.Join("\n", lines) + "\n", Utf8);

    private static void MetaFile(string path, object meta)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(meta), Utf8);
    }

    private static long Bytes(string s) => Utf8.GetByteCount(s);

    private static void MakeZip(string path, params (string Entry, string Content)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, content) in entries)
        {
            using var s = z.CreateEntry(entry, CompressionLevel.Optimal).Open();
            s.Write(Utf8.GetBytes(content));
        }
    }

    // ------------------------------------------------------------------ Lauf und Auswertung

    private CatalogScanSummary Scan(string project = Proj, string[]? archives = null, Action<CatalogProgress>? progress = null,
        CancellationToken ct = default, TimeSpan? every = null, TimeZoneInfo? zone = null, Func<string, Stream, Stream>? wrap = null,
        Action<string>? zipOpened = null, StatsStore? store = null) =>
        StatsScanner.ScanProject(store ?? _store, Projects, project, archives ?? [Ablage], progress ?? (_ => { }), ct, every,
            zone ?? TimeZoneInfo.Utc, new StatsScanner.ScanProbe { Wrap = wrap, ZipOpened = zipOpened });

    private StatsOverview O(StatsStore? store = null) => (store ?? _store).Overview(new DateOnly(2026, 1, 1));

    private static long Answers(StatsOverview o, string kind, string key) =>
        o.Usage.Where(u => u.Kind == kind && u.Key == key).Sum(u => u.Answers);

    private static long Input(StatsOverview o, string kind, string key) =>
        o.Usage.Where(u => u.Kind == kind && u.Key == key).Sum(u => u.Input);

    private static StatsOverviewTool? Tool(StatsOverview o, string kind, string key, bool byUser = false) =>
        o.Tools.SingleOrDefault(t => t.Kind == kind && t.Key == key && t.ByUser == byUser);

    private static Dictionary<(string Type, DateOnly? Day), long> Runs(StatsOverview o) =>
        o.Runs.GroupBy(r => (r.AgentType, r.Day)).ToDictionary(g => g.Key, g => g.Sum(r => r.Runs));

    /// <summary>Alle Zahlen der Übersicht, die eine Doppelzählung verändern würde (mit <paramref name="s"/> nur diese Sitzung).</summary>
    private static string Totals(StatsOverview o, int? s = null) => JsonSerializer.Serialize(new
    {
        usage = o.Usage.Where(u => s is null || u.S == s).OrderBy(u => u.S).ThenBy(u => u.Kind).ThenBy(u => u.Key).ThenBy(u => u.Day)
            .Select(u => $"{u.S}|{u.Day}|{u.Kind}|{u.Key}|{u.Answers}|{u.Input}|{u.Out}"),
        context = o.Context.Where(c => s is null || c.S == s).Select(c => $"{c.S}|{c.Day}|{c.Requests}|{c.Sum}|{c.Max}"),
        tools = o.Tools.Where(t => s is null || t.S == s).OrderBy(t => t.Kind).ThenBy(t => t.Key)
            .Select(t => $"{t.S}|{t.Kind}|{t.Key}|{t.Agent}|{t.ByUser}|{t.Calls}|{t.Est}"),
        runs = o.Runs.Where(r => s is null || r.S == s).Select(r => $"{r.S}|{r.Day}|{r.AgentType}|{r.Runs}"),
        sessions = o.Sessions.Where((_, i) => s is null || i == s).Select(x => $"{x.Id}|{x.Cwd}|{x.Baseline}|{x.BaselineDay}"),
    });

    /// <summary>Bricht ab, sobald mehr als <paramref name="limit"/> Bytes gelesen sind (Abbruch mitten in einer Datei).</summary>
    private sealed class CancelAfter(Stream inner, long limit, CancellationTokenSource cts) : Stream
    {
        private long _read;
        public override bool CanRead => true;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            _read += n;
            if (_read > limit) cts.Cancel();
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------------ Inkrementell

    [Fact]
    public void Zweiter_Lauf_liest_nur_Neues()
    {
        var path = Claude(Proj, "S1.jsonl");
        Write(path, Prompt("Hallo"), Answer("m1", input: 100), Answer("m2", input: 200));
        var first = new List<CatalogProgress>();

        var r1 = Scan(progress: first.Add);

        Assert.Equal(new CatalogScanSummary(1, 2, new FileInfo(path).Length, false), r1);
        Assert.Equal(new CatalogProgress(0, r1.Bytes, 0), first[0]);
        Assert.Equal(new CatalogProgress(r1.Bytes, r1.Bytes, 2), first[^1]);
        // unverändert: nichts zu lesen
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan());

        var tail = Answer("m3", input: 300) + "\n";
        File.AppendAllText(path, tail, Utf8);
        var r3 = Scan();

        Assert.Equal(new CatalogScanSummary(1, 1, Bytes(tail), false), r3);
        var o = O();
        Assert.Equal(3, Answers(o, "all", "main"));
        Assert.Equal(600, Input(o, "all", "main"));
        var session = Assert.Single(o.Sessions);
        Assert.Equal(("S1", Cwd, 100L, (DateOnly?)D1), (session.Id, session.Cwd, session.Baseline, session.BaselineDay));
        Assert.Equal(new StatsOverviewContext(0, D1, 3, 600, 300), Assert.Single(o.Context));
        Assert.Equal(new FileInfo(path).Length, _store.FileState(ClaudeKey(@"C--Projekt\S1.jsonl"))!.Offset);
    }

    [Fact]
    public void Kopierte_Antworten_eines_Forks_zaehlen_beim_Original_auch_bei_juengerer_Aenderung_des_Forks()
    {
        // s1 entstand zuerst, s2 (Fork) danach und ist jünger geändert – die Änderungszeit läse s2 zuerst
        var day3 = "2026-11-23T10:00:00.000Z";
        var s1 = Claude(Proj, "S1.jsonl");
        var s2 = Claude(Proj, "S2.jsonl");
        Write(s1, Prompt("Hallo"), ToolCall("m1", "toolu_X", "Bash", new { command = "ls" }));
        Write(s2, Prompt("Fork", day3), ToolCall("m1", "toolu_X", "Bash", new { command = "ls" }, ts: day3),
            Answer("m9", input: 500, ts: day3));
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(s1, now.AddHours(-3));
        File.SetCreationTimeUtc(s1, now.AddHours(-4));
        File.SetLastWriteTimeUtc(s2, now.AddHours(-1));
        File.SetCreationTimeUtc(s2, now.AddHours(-2));

        Assert.Equal(2, Scan().NewRefs);

        var o = O();
        Assert.Equal(2, Answers(o, "all", "main"));   // m1 einmal, dazu m9
        var i1 = o.Sessions.ToList().FindIndex(x => x.Id == "S1");
        var i2 = o.Sessions.ToList().FindIndex(x => x.Id == "S2");
        Assert.True(i1 >= 0 && i2 >= 0);
        Assert.Equal(1, o.Usage.Where(u => u.S == i1 && u.Kind == "all" && u.Key == "main").Sum(u => u.Answers));
        Assert.Equal(1, o.Usage.Where(u => u.S == i2 && u.Kind == "all" && u.Key == "main").Sum(u => u.Answers));
        Assert.Equal((100L, (DateOnly?)D1), (o.Sessions[i1].Baseline, o.Sessions[i1].BaselineDay));
        Assert.NotNull(o.Sessions[i1].Last);
        Assert.Equal((500L, (DateOnly?)new DateOnly(2026, 11, 23)), (o.Sessions[i2].Baseline, o.Sessions[i2].BaselineDay));
        Assert.Equal(1, Tool(o, "tool", "Bash")!.Calls);
        Assert.Single(o.Tools, t => t.S == i1);
        Assert.DoesNotContain(o.Tools, t => t.S == i2);
    }

    [Fact]
    public void Halbe_letzte_Zeile_erst_im_naechsten_Lauf()
    {
        var path = Claude(Proj, "S1.jsonl");
        Write(path, Answer("m1", input: 100));
        var line = Answer("m2", input: 50);
        var half = line[..30];
        File.AppendAllText(path, half, Utf8);

        Assert.Equal(1, Scan().NewRefs);
        var state = _store.FileState(ClaudeKey(@"C--Projekt\S1.jsonl"))!;
        Assert.Equal(new FileInfo(path).Length - Bytes(half), state.Offset);   // nicht über die halbe Zeile hinaus

        // die Zeile ist ganz, aber noch ohne „\n“: zählt noch nicht
        File.AppendAllText(path, line[30..], Utf8);
        Assert.Equal(0, Scan().NewRefs);
        Assert.Equal(new FileInfo(path).Length - Bytes(line), _store.FileState(ClaudeKey(@"C--Projekt\S1.jsonl"))!.Offset);

        // mit „\r\n“: jetzt einmal
        File.AppendAllText(path, "\r\n", Utf8);
        var r = Scan();
        Assert.Equal(1, r.NewRefs);
        Assert.Equal(Bytes(line) + 2, r.Bytes);
        Assert.Equal(150, Input(O(), "all", "main"));
        Assert.Equal(new FileInfo(path).Length, _store.FileState(ClaudeKey(@"C--Projekt\S1.jsonl"))!.Offset);
    }

    [Fact]
    public void Datei_gekuerzt_von_vorn_ohne_Doppel()
    {
        var path = Claude(Proj, "S1.jsonl");
        Write(path, Answer("m1", input: 100), ToolCall("m2", "t1", "Bash", new { command = "x" }), Result("t1", "12345678"),
            Answer("m3", input: 300));
        Assert.Equal(3, Scan().NewRefs);
        var before = Totals(O());

        // kürzer als beim letzten Lauf: von vorn, ohne doppelte Antworten, Aufrufe und Ergebnisse
        Write(path, Answer("m1", input: 100), ToolCall("m2", "t1", "Bash", new { command = "x" }), Result("t1", "12345678"));
        var shorter = Scan();
        Assert.Equal(0, shorter.NewRefs);
        Assert.Equal(new FileInfo(path).Length, shorter.Bytes);
        Assert.Equal(before, Totals(O()));

        // länger, aber mit anderem Anfang: auch von vorn; nur m4 ist neu
        Write(path, Prompt("Ganz anders"), Answer("m1", input: 100), ToolCall("m2", "t1", "Bash", new { command = "x" }),
            Result("t1", "12345678"), Answer("m3", input: 300), Answer("m4", input: 400));
        var changed = Scan();
        Assert.Equal(1, changed.NewRefs);
        Assert.Equal(new FileInfo(path).Length, changed.Bytes);

        var o = O();
        Assert.Equal(4, Answers(o, "all", "main"));
        Assert.Equal(900, Input(o, "all", "main"));   // m2 trägt die Standardwerte (100)
        Assert.Equal(4, Assert.Single(o.Context).Requests);
        var bash = Tool(o, "tool", "Bash")!;
        Assert.Equal((1L, 2L), (bash.Calls, bash.Est));   // 8 Zeichen ÷ 4, einmal
    }

    // ------------------------------------------------------------------ Kopien

    [Fact]
    public void Rohkopie_nach_Entfernen_des_Originals_zaehlt_nichts_doppelt()
    {
        // Haupt- und Agentenprotokoll bei Claude, später alles nur noch im Archiv
        var main = new[]
        {
            Prompt("Hallo"), Answer("m1"), ToolCall("m2", "t1", "Read", new { file_path = @"C:\Projekt\a.txt" }), Result("t1", "abcdefgh"),
            StatsLines.Command("mein-skill", "c1"), StatsLines.Meta(new string('s', 40), parentUuid: "c1"), Answer("m3"),
        };
        string[] agent = [Answer("a1", input: 7)];
        Write(Claude(Proj, "S1.jsonl"), main);
        Write(Claude(Proj, "S1", "subagents", "agent-x.jsonl"), agent);
        MetaFile(Claude(Proj, "S1", "subagents", "agent-x.meta.json"), new { agentType = "art-x" });
        // nur das Hauptprotokoll verschwindet, der Ordner mit dem Agenten bleibt bei Claude (der Agent steht zweimal im Plan)
        Write(Claude(Proj, "S2.jsonl"), Answer("n1"));
        Write(Claude(Proj, "S2", "subagents", "agent-y.jsonl"), Answer("b1", input: 9));
        MetaFile(Claude(Proj, "S2", "subagents", "agent-y.meta.json"), new { agentType = "art-y" });
        Assert.Equal(6, Scan().NewRefs);
        var before = O();
        Assert.Equal(1, Tool(before, "skill", "mein-skill", byUser: true)!.Calls);

        // das Archiv kopierte, Claude schrieb danach noch ein Stück, dann räumte Claude auf
        Write(Copy(Proj, "S1.jsonl"), [.. main, Answer("m4", input: 40)]);
        Write(Copy(Proj, "S1", "subagents", "agent-x.jsonl"), [.. agent, Answer("a2", input: 8)]);
        MetaFile(Copy(Proj, "S1", "subagents", "agent-x.meta.json"), new { agentType = "art-x" });
        Write(Copy(Proj, "S2.jsonl"), Answer("n1"), Answer("n2", input: 30));
        Write(Copy(Proj, "S2", "subagents", "agent-y.jsonl"), Answer("b1", input: 9), Answer("b2", input: 11));
        MetaFile(Copy(Proj, "S2", "subagents", "agent-y.meta.json"), new { agentType = "art-y" });
        File.Delete(Claude(Proj, "S1.jsonl"));
        Directory.Delete(Claude(Proj, "S1"), recursive: true);
        File.Delete(Claude(Proj, "S2.jsonl"));

        var r = Scan();

        Assert.Equal(4, r.NewRefs);   // m4, a2, n2, b2
        var o = O();
        Assert.Equal(6, Answers(o, "all", "main"));
        Assert.Equal(4, Answers(o, "all", "agent"));
        Assert.Equal(2, Answers(o, "agent", "art-x"));
        Assert.Equal(2, Answers(o, "agent", "art-y"));
        Assert.Equal(1, Tool(o, "skill", "mein-skill", byUser: true)!.Calls);
        Assert.Equal(10, Tool(o, "skill", "mein-skill", byUser: true)!.Est);
        Assert.Equal(1, Tool(o, "tool", "Read")!.Calls);
        Assert.Equal(1, Tool(o, "file", "a.txt")!.Calls);
        Assert.Equal(2, Tool(o, "file", "a.txt")!.Est);
        Assert.Equal(2, o.Runs.Sum(x => x.Runs));   // je Agentendatei ein Lauf, auch mit Kopie
        Assert.Equal(new Dictionary<string, long> { ["S1"] = 4, ["S2"] = 2 }, o.Context.ToDictionary(c => o.Sessions[c.S].Id, c => c.Requests));
        Assert.Equal(Bytes(Answer("m4", input: 40)) + 1 + Bytes(Answer("a2", input: 8)) + 1 + Bytes(Answer("n2", input: 30)) + 1
            + Bytes(Answer("b2", input: 11)) + 1, r.Bytes);

        // ein zweiter Lauf: nichts mehr
        Assert.Equal(0, Scan().Files);
        Assert.Equal(Totals(o), Totals(O()));
    }

    [Fact]
    public void Zip_nach_Rohkopie_nichts_doppelt()
    {
        string[] main = [Answer("m1", input: 10), ToolCall("m2", "t1", "Bash", new { command = "x" }), Result("t1", "1234"), Answer("m3", input: 30)];
        string[] agent = [Answer("a1", input: 5)];
        Write(Copy(Proj, "S1.jsonl"), main);
        Write(Copy(Proj, "S1", "subagents", "agent-z.jsonl"), agent);
        MetaFile(Copy(Proj, "S1", "subagents", "agent-z.meta.json"), new { agentType = "art-z" });
        Assert.Equal(4, Scan().NewRefs);
        var before = Totals(O(), 0);

        var zip = Zip("archiv-2026-11-01_2026-11-20.zip");
        MakeZip(zip,
            ("C--Projekt/S1.jsonl", string.Join("\n", main) + "\n"),
            ("C--Projekt/S1/subagents/agent-z.jsonl", string.Join("\n", agent) + "\n"),
            ("C--Projekt/S1/subagents/agent-z.meta.json", JsonSerializer.Serialize(new { agentType = "art-z" })),
            ("C--Projekt/S2.jsonl", Answer("k1", input: 2) + "\n"),
            ("C--Projekt/S2/subagents/agent-w.jsonl", Answer("w1", input: 3) + "\n"),
            ("C--Projekt/S2/subagents/agent-w.meta.json", JsonSerializer.Serialize(new { agentType = "art-zip" })));
        Directory.Delete(Copy(Proj), recursive: true);
        var opened = new List<string>();

        var r = Scan(zipOpened: opened.Add);

        Assert.Equal(2, r.NewRefs);
        Assert.NotEmpty(opened);
        var o = O();
        Assert.Equal(4, Answers(o, "all", "main"));
        Assert.Equal(2, Answers(o, "all", "agent"));
        Assert.Equal(1, Answers(o, "agent", "art-zip"));   // Art aus der Meta im Zip
        Assert.Equal(1, Answers(o, "agent", "art-z"));
        Assert.Equal(1, Tool(o, "tool", "Bash")!.Calls);
        Assert.Equal(1, Tool(o, "tool", "Bash")!.Est);
        Assert.Equal(2, o.Runs.Sum(x => x.Runs));
        Assert.Equal(new[] { 3L, 1L }, o.Context.OrderBy(c => c.S).Select(c => c.Requests));
        Assert.Equal("S1", o.Sessions[0].Id);
        Assert.Equal(before, Totals(o, 0));

        // zweiter Lauf: das Zip trägt seine Marke und wird nicht mehr geöffnet
        opened.Clear();
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan(zipOpened: opened.Add));
        Assert.Empty(opened);
        Assert.Equal(Totals(o), Totals(O()));
    }

    [Fact]
    public void Beschaedigter_Zip_Eintrag_wird_uebergangen_und_nicht_neu_entpackt()
    {
        // wie ArtifactCatalogScannerTests.Beschaedigter_Zip_Eintrag_wird_nicht_neu_entpackt (derselbe Weg über TranscriptFileScan)
        var zip = Zip("archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zip, ("C--Projekt/S3.jsonl", Answer("g1", input: 7) + "\n"), ("C--Projekt/S4.jsonl", Answer("k1", input: 9) + "\n"));
        ArtifactCatalogScannerTests.Damage(zip, "C--Projekt/S4.jsonl");
        var opened = new List<string>();
        var damagedKey = "zip:" + zip + @"|C--Projekt\S4.jsonl";
        var markKey = "zip:" + zip + @"|C--Projekt\";

        var r1 = Scan(zipOpened: opened.Add);
        Assert.Equal(new CatalogScanSummary(1, 1, r1.Bytes, false), r1);
        Assert.Equal(1, Answers(O(), "all", "main"));
        Assert.Equal(7, Input(O(), "all", "main"));
        Assert.Equal(StatsScanner.DamagedOffset, _store.FileState(damagedKey)!.Offset);
        Assert.Null(_store.FileState(markKey));
        Assert.Equal(2, opened.Count);   // auflisten und lesen

        // nächster Lauf: nur auflisten, der beschädigte Eintrag wird nicht neu entpackt
        opened.Clear();
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan(zipOpened: opened.Add));
        Assert.Single(opened);
        Assert.Null(_store.FileState(markKey));

        var changed = DateTime.UtcNow.AddMinutes(-5);
        File.SetLastWriteTimeUtc(zip, changed);
        opened.Clear();
        Assert.Equal(0, Scan(zipOpened: opened.Add).NewRefs);
        Assert.Equal(2, opened.Count);
        Assert.Equal(changed.Ticks, _store.FileState(damagedKey)!.MTimeTicks);
        Assert.Equal(1, Answers(O(), "all", "main"));
    }

    // ------------------------------------------------------------------ Agenten

    [Fact]
    public void Agentenprotokoll_zaehlt_mit_Art_aus_Meta()
    {
        Write(Claude(Proj, "S1.jsonl"), Answer("m1"), AgentCall("m2", "toolu_A", "aufruf-art"), Result("toolu_A", "fertig"));
        Write(Claude(Proj, "S1", "subagents", "agent-a1.jsonl"), Prompt("Auftrag"), Answer("a1"), Answer("a2"));
        MetaFile(Claude(Proj, "S1", "subagents", "agent-a1.meta.json"), new { agentType = "meta-art", toolUseId = "toolu_A" });
        // Workflow-Agent tiefer unter subagents, Meta ohne toolUseId
        Write(Claude(Proj, "S1", "subagents", "workflows", "wf_x", "agent-w1.jsonl"), Answer("w1"));
        MetaFile(Claude(Proj, "S1", "subagents", "workflows", "wf_x", "agent-w1.meta.json"), new { agentType = "workflow-art" });

        var r = Scan();

        Assert.Equal(5, r.NewRefs);
        Assert.Equal(3, r.Files);
        var o = O();
        Assert.Equal(2, Answers(o, "all", "main"));
        Assert.Equal(3, Answers(o, "all", "agent"));
        Assert.Equal(2, Answers(o, "agent", "meta-art"));   // die Meta geht dem Aufruf vor
        Assert.Equal(1, Answers(o, "agent", "workflow-art"));
        Assert.Equal(0, Answers(o, "agent", "aufruf-art"));
        Assert.Equal(new Dictionary<(string, DateOnly?), long> { [("meta-art", D1)] = 1, [("workflow-art", D1)] = 1 }, Runs(o));
        // der Agent-Aufruf ist kein Werkzeug, sein Ergebnis fällt weg
        Assert.Empty(o.Tools);
        Assert.Single(o.Sessions);   // Agenten zählen zu ihrer Sitzung
    }

    [Fact]
    public void Agent_ohne_Meta_Art_aus_dem_Aufruf()
    {
        // (a) Aufruf und Agent im selben Lauf (noch nicht im Speicher)
        Write(Claude(Proj, "S1.jsonl"), Answer("m1"), AgentCall("m2", "toolu_A", "pruefer"), ToolCall("m3", "toolu_T", "Task", new { subagent_type = "aus-task" }));
        Write(Claude(Proj, "S1", "subagents", "agent-a.jsonl"), Answer("a1"));
        MetaFile(Claude(Proj, "S1", "subagents", "agent-a.meta.json"), new { toolUseId = "toolu_A" });
        Write(Claude(Proj, "S1", "subagents", "agent-t.jsonl"), Answer("t1"));
        MetaFile(Claude(Proj, "S1", "subagents", "agent-t.meta.json"), new { agentType = " ", toolUseId = "toolu_T" });
        Assert.Equal(5, Scan().NewRefs);
        Assert.Equal("pruefer", _store.AgentCallType(Proj, "toolu_A"));

        // (b) der Aufruf ist aus einem früheren Lauf im Speicher, der Agent kommt später
        Append(Claude(Proj, "S1.jsonl"), AgentCall("m4", "toolu_B", "code-reviewer"));
        Assert.Equal(1, Scan().NewRefs);
        Write(Claude(Proj, "S1", "subagents", "agent-b.jsonl"), Answer("b1"));
        MetaFile(Claude(Proj, "S1", "subagents", "agent-b.meta.json"), new { toolUseId = "toolu_B" });
        Assert.Equal(1, Scan().NewRefs);

        var o = O();
        Assert.Equal(1, Answers(o, "agent", "pruefer"));
        Assert.Equal(1, Answers(o, "agent", "aus-task"));
        Assert.Equal(1, Answers(o, "agent", "code-reviewer"));
        Assert.Equal(new Dictionary<(string, DateOnly?), long>
        {
            [("pruefer", D1)] = 1, [("aus-task", D1)] = 1, [("code-reviewer", D1)] = 1,
        }, Runs(o));
    }

    [Fact]
    public void Agent_ohne_beides_ohne_Art()
    {
        Write(Claude(Proj, "S1.jsonl"), Answer("m1"), AgentCall("m2", "toolu_X", null));   // Aufruf ohne subagent_type
        Write(Claude(Proj, "S1", "subagents", "agent-ohne.jsonl"), Answer("a1"));          // keine Meta
        Write(Claude(Proj, "S1", "subagents", "agent-fremd.jsonl"), Answer("a2"));
        MetaFile(Claude(Proj, "S1", "subagents", "agent-fremd.meta.json"), new { toolUseId = "toolu_unbekannt" });
        Write(Claude(Proj, "S1", "subagents", "agent-leer.jsonl"), Answer("a3"));
        MetaFile(Claude(Proj, "S1", "subagents", "agent-leer.meta.json"), new { toolUseId = "toolu_X" });
        Write(Claude(Proj, "S1", "subagents", "agent-kaputt.jsonl"), Answer("a4"));
        File.WriteAllText(Claude(Proj, "S1", "subagents", "agent-kaputt.meta.json"), "{halb", Utf8);

        Assert.Equal(6, Scan().NewRefs);

        // später klärt sich die Art: die Datei behält die beim ersten Zählen festgelegte
        MetaFile(Claude(Proj, "S1", "subagents", "agent-ohne.meta.json"), new { agentType = "spaet" });
        Append(Claude(Proj, "S1", "subagents", "agent-ohne.jsonl"), Answer("a5"));
        Assert.Equal(1, Scan().NewRefs);

        var o = O();
        Assert.Equal(5, Answers(o, "agent", ""));
        Assert.Equal(0, Answers(o, "agent", "spaet"));
        Assert.Equal(new Dictionary<(string, DateOnly?), long> { [("", D1)] = 4 }, Runs(o));
        Assert.Equal("", _store.AgentTypeOf(Proj, ClaudeKey(@"C--Projekt\S1\subagents\agent-ohne.jsonl")));
    }

    [Fact]
    public void Laeufe_je_Art()
    {
        var d2 = "2026-11-21T08:00:00.000Z";
        Write(Claude(Proj, "S1.jsonl"), Answer("m1"));
        foreach (var (name, type, ts) in new[] { ("a1", "a", T), ("a2", "a", d2), ("b1", "b", T) })
        {
            Write(Claude(Proj, "S1", "subagents", $"agent-{name}.jsonl"), Prompt("Auftrag", ts), Answer(name + "-1", ts: ts), Answer(name + "-2", ts: d2));
            MetaFile(Claude(Proj, "S1", "subagents", $"agent-{name}.meta.json"), new { agentType = type });
        }
        // ein Agent ohne Antwort zählt keinen Lauf
        Write(Claude(Proj, "S1", "subagents", "agent-still.jsonl"), Prompt("Auftrag"));
        MetaFile(Claude(Proj, "S1", "subagents", "agent-still.meta.json"), new { agentType = "a" });

        Scan();
        var o = O();
        Assert.Equal(new Dictionary<(string, DateOnly?), long> { [("a", D1)] = 1, [("a", D2)] = 1, [("b", D1)] = 1 }, Runs(o));
        Assert.Equal(4, Answers(o, "agent", "a"));
        Assert.Equal(2, Answers(o, "agent", "b"));

        // mehr Zeilen in einer gezählten Datei und die erste Antwort des stillen Agenten: nur dessen Lauf kommt dazu
        Append(Claude(Proj, "S1", "subagents", "agent-a1.jsonl"), Answer("a1-3", ts: d2));
        Append(Claude(Proj, "S1", "subagents", "agent-still.jsonl"), Answer("s-1", ts: d2));
        Assert.Equal(2, Scan().NewRefs);
        Assert.Equal(new Dictionary<(string, DateOnly?), long> { [("a", D1)] = 1, [("a", D2)] = 2, [("b", D1)] = 1 }, Runs(O()));
    }

    [Fact]
    public void Agent_Kontext_zaehlt_nicht_zum_Kontext()
    {
        Write(Claude(Proj, "S1.jsonl"), Answer("m1", input: 1000), Answer("m2", input: 3000),
            Answer("s1", input: 70_000, sidechain: true));   // ältere Fassung: Agent im Hauptprotokoll
        Write(Claude(Proj, "S1", "subagents", "agent-a.jsonl"), Answer("a1", input: 50_000));
        MetaFile(Claude(Proj, "S1", "subagents", "agent-a.meta.json"), new { agentType = "x" });

        Assert.Equal(4, Scan().NewRefs);

        var o = O();
        Assert.Equal(new StatsOverviewContext(0, D1, 2, 4000, 3000), Assert.Single(o.Context));
        Assert.Equal(1000, Assert.Single(o.Sessions).Baseline);
        Assert.Equal(2, Answers(o, "all", "main"));
        Assert.Equal(2, Answers(o, "all", "agent"));
        Assert.Equal(120_000, Input(o, "all", "agent"));
        Assert.Equal(1, Answers(o, "agent", ""));   // die Zeile mit isSidechain hat keine Art
        Assert.Equal(1, Runs(o).Values.Sum());     // und keinen Lauf (keine Agentendatei)
    }

    // ------------------------------------------------------------------ Tag

    [Fact]
    public void Tag_in_Ortszeit_ueber_Mitternacht_und_Sommerzeit()
    {
        var berlin = Berlin();
        string[] times =
        [
            "2026-11-19T22:30:00Z", "2026-11-19T23:30:00Z",   // Winterzeit (+1): 23:30 bzw. 00:30 am nächsten Tag
            "2026-07-01T21:30:00Z", "2026-07-01T22:30:00Z",   // Sommerzeit (+2)
            "2026-03-28T23:30:00Z", "2026-03-29T22:30:00Z",   // um die Umstellung am 29. März
            "2026-10-24T22:30:00Z", "2026-10-25T23:30:00Z",   // um die Umstellung am 25. Oktober
        ];
        Write(Claude(Proj, "S1.jsonl"), times.Select((t, i) => Answer("m" + i, input: i + 1, ts: t)).ToArray());
        using var utc = StatsStore.Open(StatsPaths.ForTesting(_tmp.Combine("stats-utc")), out _, out _);

        Scan(zone: berlin);
        Scan(zone: TimeZoneInfo.Utc, store: utc);

        // Tag → Antworten (je Antwort eine eigene Eingabe 1 … 8, damit sich die Tage zuordnen lassen)
        static Dictionary<DateOnly, long> Days(StatsOverview o) =>
            o.Usage.Where(u => u.Kind == "all").GroupBy(u => u.Day!.Value).ToDictionary(g => g.Key, g => g.Sum(u => u.Input));
        Assert.Equal(new Dictionary<DateOnly, long>
        {
            [new(2026, 11, 19)] = 1, [new(2026, 11, 20)] = 2, [new(2026, 7, 1)] = 3, [new(2026, 7, 2)] = 4,
            [new(2026, 3, 29)] = 5, [new(2026, 3, 30)] = 6, [new(2026, 10, 25)] = 7, [new(2026, 10, 26)] = 8,
        }, Days(O()));
        Assert.Equal(new Dictionary<DateOnly, long>
        {
            [new(2026, 11, 19)] = 1 + 2, [new(2026, 7, 1)] = 3 + 4, [new(2026, 3, 28)] = 5, [new(2026, 3, 29)] = 6,
            [new(2026, 10, 24)] = 7, [new(2026, 10, 25)] = 8,
        }, Days(O(utc)));
        // die Grundlast trägt den Tag ihrer Antwort in der Zeitzone, last die späteste Antwort (UTC)
        Assert.Equal(new DateOnly(2026, 11, 19), O().Sessions.Single().BaselineDay);
        Assert.Equal(new DateTimeOffset(2026, 11, 19, 23, 30, 0, TimeSpan.Zero), O().Sessions.Single().Last);
    }

    private static TimeZoneInfo Berlin()
    {
        foreach (var id in new[] { "Europe/Berlin", "W. Europe Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }
        throw new InvalidOperationException("Zeitzone Berlin fehlt.");
    }

    // ------------------------------------------------------------------ Ablauf

    [Fact]
    public void Abbruch_je_Zeile()
    {
        // (a) mitten in einer großen Datei: was ausgewertet ist, steht mit passendem Lesestand im Speicher; der Rest kommt danach
        var path = Claude(Proj, "S1.jsonl");
        const int count = 1000;
        Write(path, Enumerable.Range(0, count).Select(i => Answer("m" + i, input: 1)).ToArray());
        using (var cts = new CancellationTokenSource())
        {
            var r1 = Scan(ct: cts.Token, wrap: (_, s) => new CancelAfter(s, 70 * 1024, cts));
            Assert.True(r1.Cancelled);
            Assert.InRange(r1.NewRefs, 1, count - 1);
            var state = _store.FileState(ClaudeKey(@"C--Projekt\S1.jsonl"))!;
            Assert.InRange(state.Offset, 1, new FileInfo(path).Length - 1);
            Assert.Equal((byte)'\n', File.ReadAllBytes(path)[state.Offset - 1]);   // an einer Zeilengrenze
            Assert.Equal(r1.NewRefs, Answers(O(), "all", "main"));

            var r2 = Scan();
            Assert.False(r2.Cancelled);
            Assert.Equal(count - r1.NewRefs, r2.NewRefs);
            Assert.Equal(count, Answers(O(), "all", "main"));
        }

        // (b) vor jeder Datei: nach der ersten Datei abgebrochen, die zweite wird nicht mehr gelesen
        var newer = Claude(Proj, "S_neu.jsonl");
        var older = Claude(Proj, "S_alt.jsonl");
        Write(newer, Answer("n1"));
        Write(older, Answer("o1"));
        File.SetLastWriteTimeUtc(newer, DateTime.UtcNow.AddMinutes(-1));
        File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddHours(-1));
        File.SetCreationTimeUtc(newer, DateTime.UtcNow.AddMinutes(-1));
        File.SetCreationTimeUtc(older, DateTime.UtcNow.AddHours(-1));
        using (var cts = new CancellationTokenSource())
        {
            var r = Scan(ct: cts.Token, every: TimeSpan.Zero, progress: p =>
            {
                if (p.BytesDone > 0) cts.Cancel();
            });
            Assert.True(r.Cancelled);
            Assert.Equal(1, r.Files);
            Assert.NotNull(_store.FileState(ClaudeKey(@"C--Projekt\S_alt.jsonl")));
            Assert.Null(_store.FileState(ClaudeKey(@"C--Projekt\S_neu.jsonl")));
        }

        // (c) schon abgebrochen: nichts
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            Assert.Equal(new CatalogScanSummary(0, 0, 0, true), Scan(ct: cts.Token));
        }
    }

    [Fact]
    public void Belegte_Datei_wirft_nach_drei_Versuchen()
    {
        Write(Claude(Proj, "S1.jsonl"), Answer("m1"));
        using var other = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _store.DatabasePath, Pooling = false }.ToString());
        other.Open();
        using (var hold = other.CreateCommand())
        {
            hold.CommandText = "BEGIN IMMEDIATE;";
            hold.ExecuteNonQuery();
        }

        var e = Assert.Throws<SqliteException>(() => Scan());
        Assert.Equal(5, e.SqliteErrorCode & 0xFF);   // SQLITE_BUSY

        using (var release = other.CreateCommand())
        {
            release.CommandText = "ROLLBACK;";
            release.ExecuteNonQuery();
        }
        Assert.Null(_store.FileState(ClaudeKey(@"C--Projekt\S1.jsonl")));   // der Lesestand rückt nur mit einem Commit vor
        Assert.Equal(1, Scan().NewRefs);
    }

    // ------------------------------------------------------------------ Werkzeuge und Skills

    [Fact]
    public void Werkzeuge_Skills_und_eingebaute_Befehle()
    {
        Write(Claude(Proj, "S1.jsonl"),
            StatsLines.Command("mein-skill", "c1"), Blob("tb1"), StatsLines.Meta(new string('a', 400), parentUuid: "c1"), Answer("m1"),
            StatsLines.Command("clear", "c2"), StatsLines.Meta("<local-command-caveat>x</local-command-caveat>", parentUuid: "c2"), Answer("m2"),
            StatsLines.Command("model", "c3"), Answer("m3"),
            StatsLines.Command("verfaellt", "c4"), Answer("m4"), StatsLines.Meta(new string('b', 80), parentUuid: "c4"),
            StatsLines.Command("y", "c5"), StatsLines.Command("z", "c6"), StatsLines.Meta(new string('c', 80), parentUuid: "c5"),
            StatsLines.Meta(new string('d', 40), parentUuid: "c6"),
            ToolCall("m5", "t9", "Skill", new { skill = "werkzeug-skill" }), Result("t9", "ok"),
            StatsLines.Meta(new object[] { new { type = "text", text = new string('e', 798) } }, sourceToolUseId: "t9"),
            ToolCall("m6", "t10", "mcp__claude_ai_Docs__read", new { id = "x" }), Result("t10", "12345678"),
            Blob("tb2"), Blob("t10"));

        Assert.Equal(6, Scan().NewRefs);

        var o = O();
        Assert.Equal((1L, 100L), (Tool(o, "skill", "mein-skill", byUser: true)!.Calls, Tool(o, "skill", "mein-skill", byUser: true)!.Est));
        Assert.Equal((1L, 10L), (Tool(o, "skill", "z", byUser: true)!.Calls, Tool(o, "skill", "z", byUser: true)!.Est));
        Assert.Equal((1L, 200L), (Tool(o, "skill", "werkzeug-skill")!.Calls, Tool(o, "skill", "werkzeug-skill")!.Est));
        Assert.Equal((1L, 2L), (Tool(o, "mcp", "claude_ai_Docs/read")!.Calls, Tool(o, "mcp", "claude_ai_Docs/read")!.Est));
        // eingebaute Befehle, Befehle ohne Inhalt und verfallene zählen nicht; Kopien in api-request-blob auch nicht
        Assert.Equal(4, o.Tools.Count);
        Assert.Null(Tool(o, "tool", "Bash"));
    }

    /// <summary>Zeile, ob der Vorfilter sie übergeht, ob der Parser sie liest (Zeilen mit „type“ vorn wie bei Claude).</summary>
    public static TheoryData<string, bool, bool> VorfilterZeilen()
    {
        var answer = Answer("m1");
        string As(string type) => answer.Replace("{\"type\":\"assistant\"", "{\"type\":\"" + type + "\"", StringComparison.Ordinal);
        return new TheoryData<string, bool, bool>
        {
            { Blob("t1"), true, false },                       // api-request-blob mit der Kopie eines tool_use
            { As("api-request"), true, false },
            { As("api-request-shape"), true, false },
            { StatsLines.J(new { type = "file-history-snapshot", messageId = "m1" }), true, false },
            { StatsLines.J(new { type = "custom-title", customTitle = "x" }), true, false },
            { As("assistantX"), true, false },                 // beginnt wie eine Antwort, ist aber eine andere Art
            { As("users"), true, false },
            { As(""), true, false },
            { answer, false, true },
            { Result("t1", "ok"), false, true },               // user
            { As("\\u0061ssistant"), false, true },            // maskiert: der Parser liest „assistant“
            { answer.Replace("{\"type\":\"assistant\"", "{\"type\": \"assistant\"", StringComparison.Ordinal), false, true },   // mit Leerzeichen
            { StatsLines.J(new { uuid = "x", type = "api-request" }), false, false },   // type nicht vorn: der Parser entscheidet
            { "{\"type\":\"assist", false, false },             // ohne Ende
            // Anhangszeilen: übergangen nur genau in Claudes Feldfolge und mit einer Art außerhalb der sechs
            { StatsLines.Attachment(new { type = "hook_success", content = "x" }), true, false },
            { StatsLines.Attachment(new { type = "edited_text_file", filename = "x" }, parentUuid: "p1", sidechain: true), true, false },
            { StatsLines.Attachment(new { type = "instructionsX", files = Array.Empty<object>() }), true, false },
            { StatsLines.Attachment(new { type = "instructions", files = Array.Empty<object>() }), false, true },
            { StatsLines.Attachment(new { type = "skill_listing", isInitial = true, names = new[] { "a" }, content = "- a" }), false, true },
            { StatsLines.Attachment(new { type = "agent_listing_delta", isInitial = true }), false, true },
            { StatsLines.Attachment(new { type = "hook_additional_context", content = "<persisted-output>x" }, parentUuid: "p1"), false, true },
            { StatsLines.Attachment(new { type = "nested_memory", path = "C:/x", content = new { content = "> Only the start of this file is shown." } }), false, true },
            { StatsLines.Attachment(new { type = "read_truncation_notice", banner = "[Truncated: PARTIAL view", toolUseID = "t1" }), false, true },
            { StatsLines.Attachment(new { type = "instructions", changed = true }), false, false },                // eine der sechs, ohne Treffer
            { StatsLines.Attachment(new { type = "hook_success" }, agentId: "a"), false, false },                  // Agentenzeile: der Parser entscheidet
            { StatsLines.Attachment(new { type = "instructions", files = Array.Empty<object>() }, agentId: "a"), false, true },
            { StatsLines.Attachment(new { type = "hook_success" }, parentUuid: @"p\1"), false, false },             // maskiert
            { StatsLines.J(new { attachment = new { type = "hook_success" }, type = "attachment" }), false, false },   // andere Feldfolge
            { StatsLines.J(new { type = "attachment", attachment = new { type = "nested_memory", path = "C:/x", content = new { content = "> Only the start of this file is shown." } } }), false, true },   // type vorn
            { StatsLines.J(new { type = "attachment", attachment = new { type = "hook_success" } }), false, false },   // type vorn, ohne Treffer: der Parser entscheidet
        };
    }

    [Theory]
    [MemberData(nameof(VorfilterZeilen))]
    public void Vorfilter_Skipped_an_den_Grenzen(string json, bool skipped, bool parsed)
    {
        Assert.Equal(skipped, StatsScanner.Skipped(json));
        Assert.Equal(parsed, StatsLineParser.Parse(json) is not null);
        Assert.False(skipped && parsed);   // übergangen wird nur, was der Parser ohnehin verwirft
    }

    [Fact]
    public void Vorfilter_zaehlt_wie_ohne_die_uebergangenen_Zeilen()
    {
        string[] counted =
        [
            Prompt("Hallo"), StatsLines.Command("mein-skill", "c1"), StatsLines.Meta(new string('a', 400), parentUuid: "c1"), Answer("m1"),
            ToolCall("m2", "t1", "Bash", new { command = "x" }), Result("t1", "1234"), Answer("m3", read: 50),
        ];
        string[] skipped =
        [
            Blob("t1"),
            StatsLines.J(new
            {
                type = "api-request", uuid = "r1",
                message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = "t1", content = "x" } } },
            }),
            StatsLines.J(new { type = "api-request-shape", uuid = "r2" }),
            StatsLines.J(new { type = "file-history-snapshot", messageId = "m1" }),
        ];
        Assert.All(skipped, line => Assert.True(StatsScanner.Skipped(line)));
        Assert.All(counted, line => Assert.False(StatsScanner.Skipped(line)));
        var mixed = new List<string>();
        for (var i = 0; i < counted.Length; i++)
        {
            mixed.Add(counted[i]);
            mixed.Add(skipped[i % skipped.Length]);   // auch zwischen Befehlszeile und Inhalt
        }
        var path = Claude(Proj, "S1.jsonl");
        Write(path, [.. mixed]);
        Assert.Equal(3, Scan().NewRefs);

        // dieselbe Sitzung ohne die übergangenen Zeilen, in einem zweiten Speicher: dieselben Zahlen
        using var clean = StatsStore.Open(StatsPaths.ForTesting(_tmp.Combine("stats-ohne")), out _, out _);
        Write(path, counted);
        Assert.Equal(3, Scan(store: clean).NewRefs);
        Assert.Equal(Totals(O(clean)), Totals(O()));
        Assert.Equal(1, Tool(O(), "skill", "mein-skill", byUser: true)!.Calls);
        Assert.Equal(1, Tool(O(), "tool", "Bash")!.Calls);
    }

    [Fact]
    public void Befehl_am_Ende_des_Lesestands_ohne_Doppel()
    {
        var path = Claude(Proj, "S1.jsonl");
        var key = ClaudeKey(@"C--Projekt\S1.jsonl");
        Write(path, Answer("m1"), StatsLines.Command("spaeter", "c1"));
        var commandAt = Bytes(Answer("m1")) + 1;

        // Claude hat den Inhalt des Befehls noch nicht geschrieben: der Lesestand bleibt am Anfang der Befehlszeile
        Assert.Equal(1, Scan().NewRefs);
        Assert.Equal(commandAt, _store.FileState(key)!.Offset);

        Append(path, StatsLines.Meta(new string('a', 400), parentUuid: "c1"), Answer("m2"));
        var r2 = Scan();
        Assert.Equal(1, r2.NewRefs);   // m2; m1 nicht noch einmal
        Assert.Equal(new FileInfo(path).Length - commandAt, r2.Bytes);
        Assert.Equal((1L, 100L), (Tool(O(), "skill", "spaeter", byUser: true)!.Calls, Tool(O(), "skill", "spaeter", byUser: true)!.Est));
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan());

        // ein eingebauter Befehl am Ende einer ruhenden Sitzung: gehalten, nach einem Lauf ohne Neues frei
        Append(path, StatsLines.Command("eingebaut", "c2"));
        var length = new FileInfo(path).Length;
        var second = Scan();
        Assert.Equal(1, second.Files);
        Assert.InRange(_store.FileState(key)!.Offset, 1, length - 1);
        Assert.Equal(1, Scan().Files);                                  // liest den Rest einmal nach, ohne Neues …
        Assert.Equal(length, _store.FileState(key)!.Offset);            // … und gibt ihn frei
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan());   // danach unverändert

        // bekannte Grenze dieser Regel: ein Inhalt, der erst danach kommt, zählt nicht mehr
        Append(path, StatsLines.Meta(new string('b', 40), parentUuid: "c2"));
        Scan();
        var o = O();
        Assert.Null(Tool(o, "skill", "eingebaut", byUser: true));
        Assert.Equal(2, Answers(o, "all", "main"));
        Assert.Single(o.Tools);
    }

    [Fact]
    public void Befehl_ueber_einen_Abbruch_geht_nicht_verloren()
    {
        // Befehl, dann viele Zeilen ohne Antwort (Eingaben), dann der Inhalt: der Abbruch fällt dazwischen
        var path = Claude(Proj, "S1.jsonl");
        var lines = new List<string> { Answer("m1"), StatsLines.Command("lang", "c1") };
        lines.AddRange(Enumerable.Range(0, 400).Select(i => Prompt("Eingabe " + i + new string('x', 300))));
        lines.Add(StatsLines.Meta(new string('a', 400), parentUuid: "c1"));
        lines.Add(Answer("m2"));
        Write(path, [.. lines]);

        var key = ClaudeKey(@"C--Projekt\S1.jsonl");
        var commandAt = Bytes(Answer("m1")) + 1;
        using (var cts = new CancellationTokenSource())
        {
            var r1 = Scan(ct: cts.Token, wrap: (_, s) => new CancelAfter(s, 70 * 1024, cts));
            Assert.True(r1.Cancelled);
            Assert.Equal(1, r1.NewRefs);
        }
        Assert.Equal(commandAt, _store.FileState(key)!.Offset);

        // noch ein Abbruch vor dem Inhalt, die Datei ist unverändert: der Lauf kam nicht ans Ende, die Befehlszeile wartet weiter
        using (var cts = new CancellationTokenSource())
        {
            var again = Scan(ct: cts.Token, wrap: (_, s) => new CancelAfter(s, 70 * 1024, cts));
            Assert.True(again.Cancelled);
            Assert.Equal(0, again.NewRefs);
        }
        Assert.Equal(commandAt, _store.FileState(key)!.Offset);

        Assert.Equal(1, Scan().NewRefs);
        var o = O();
        Assert.Equal(1, Tool(o, "skill", "lang", byUser: true)!.Calls);
        Assert.Equal(100, Tool(o, "skill", "lang", byUser: true)!.Est);
        Assert.Equal(2, Answers(o, "all", "main"));
    }

    [Fact]
    public void Projekt_unbekannt_oder_ungueltig_liefert_nichts()
    {
        Write(Claude(Proj, "S1.jsonl"), Answer("m1"));
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan(project: ".."));
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan(project: "C--Fehlt"));
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false),
            StatsScanner.ScanProject(_store, null, Proj, [], _ => { }, CancellationToken.None));
        Assert.Throws<ArgumentNullException>(() => StatsScanner.ScanProject(null!, Projects, Proj, [], _ => { }, CancellationToken.None));
        Assert.Throws<ArgumentNullException>(() => StatsScanner.ScanProject(_store, Projects, Proj, [], null!, CancellationToken.None));
        Assert.Empty(O().Sessions);
    }
}
