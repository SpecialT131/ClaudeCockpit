// StatsScannerHintsTests.cs – der Zähler merkt Vorkommen und Stände der Hinweise
// Zweck: Je Regel ein Protokoll bis zu HintFacts; Werkzeug und Pfad aus dem Aufruf, auch aus einem früher
//        gelesenen Stück; Forks, Rohkopien und Zips ohne Doppel, der Stand folgt der spätesten Zeile; Agenten und Sidechains ohne Stand; was nicht zählt (andere Werkzeuge, unbekannter
//        Aufruf, ohne uuid oder Zeitstempel, halbe letzte Zeile); und dass keine Zahl der Statistik, kein Lesestand, keine
//        wartende Befehlszeile und kein cwd einer Sitzung von einer Anhangszeile abhängt. Dazu HintStandData als JSON.
//        Nur künstliche Zeilen (Fabrik StatsLines) in Temp-Ordnern, wie StatsScannerTests.
// Stand: 2026-12-01
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsScannerHintsTests : IDisposable
{
    private const string Proj = "C--Projekt";
    private const string Opus = "claude-opus-5-5";
    private const string Cwd = @"C:\Projekt";
    private const string T = "2026-11-20T10:00:00.000Z";
    private const string Later = "2026-11-21T10:00:00.000Z";
    private const string Persisted = "<persisted-output>\nOutput too large";
    private const string OnlyStart = "text\n\n> Only the start of this file is shown.";
    private const string Banner = "[Truncated: PARTIAL view - lines 1-10 of 900 (28544 tokens, cap 25000). Use offset.]";
    private const string TooLarge = "File content (35464 tokens) exceeds maximum allowed tokens (25000). Use offset.";
    private const string McpSaved = "Error: result (30000 tokens) exceeds maximum allowed tokens. Output has been saved to C:\\x.txt";
    private static readonly DateOnly D1 = new(2026, 11, 20);
    private static readonly DateOnly D2 = new(2026, 11, 21);
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly TempDir _tmp = new();
    private readonly StatsStore _store;

    public StatsScannerHintsTests() => _store = StatsStore.Open(StatsPaths.ForTesting(_tmp.Combine("stats")), out _, out _);

    public void Dispose()
    {
        _store.Dispose();
        SqliteConnection.ClearAllPools();
        _tmp.Dispose();
    }

    private string Projects => _tmp.Combine("claude", "projects");
    private string Ablage => _tmp.Combine("ablage");
    private string Claude(params string[] parts) => Path.Combine([Projects, Proj, .. parts]);
    private string Copy(params string[] parts) => Path.Combine([Ablage, "sessions", Proj, .. parts]);

    // ------------------------------------------------------------------ Zeilen

    private static string Answer(string id, string ts = T) =>
        StatsLines.Assistant(id, Opus, StatsLines.Usage(100, 10, 0), null, "high", "u-" + id, Cwd, false, ts);

    private static string Call(string toolId, string name, object input, string? cwd = Cwd) =>
        StatsLines.Assistant("m-" + toolId, Opus, StatsLines.Usage(100, 10, 0),
            [new { type = "tool_use", id = toolId, name, input }], "high", "u-" + toolId, cwd, false, T);

    private static string ReadCall(string toolId, string path, string? cwd = Cwd) => Call(toolId, "Read", new { file_path = path }, cwd);

    private static string Result(string toolId, string text, string? uuid, bool error = false, string? ts = T, string? cwd = Cwd) =>
        StatsLines.J(new Dictionary<string, object?>
        {
            ["parentUuid"] = "u-" + toolId, ["isSidechain"] = false, ["type"] = "user", ["uuid"] = uuid, ["timestamp"] = ts, ["cwd"] = cwd,
            ["message"] = new
            {
                role = "user",
                content = new object[] { new { tool_use_id = toolId, type = "tool_result", content = text, is_error = error } },
            },
        });

    private static string Att(object attachment, string? uuid, string? ts = T, string? cwd = Cwd, bool sidechain = false,
        string? agentId = null, string? version = "2.1.300") =>
        StatsLines.Attachment(attachment, uuid, version, cwd, "p1", sidechain, ts, agentId);

    private static string Notice(string? toolId, string? uuid, string? ts = T, string? cwd = Cwd) => toolId is null
        ? Att(new { type = "read_truncation_notice", banner = Banner }, uuid, ts, cwd)
        : Att(new { type = "read_truncation_notice", banner = Banner, toolUseID = toolId }, uuid, ts, cwd);

    private static string Hook(string? uuid, string ts = T, params string[] content) =>
        Att(new { type = "hook_additional_context", hookEvent = "SessionStart", hookName = "SessionStart:startup", content }, uuid, ts);

    private static string Nested(string uuid, string path = @"C:\Projekt\sub\CLAUDE.md", string? ts = T, bool sidechain = false, string? agentId = null) =>
        Att(new { type = "nested_memory", path, content = new { type = "Project", path, content = OnlyStart } }, uuid, ts, sidechain: sidechain,
            agentId: agentId);

    private static string Instructions(string uuid, string ts = T, string content = "eins\nzwei", bool sidechain = false, string? agentId = null,
        string? cwd = Cwd) =>
        Att(new { type = "instructions", files = new object[] { new { path = @"C:\Projekt\CLAUDE.md", type = "Project", content } } }, uuid, ts, cwd,
            sidechain, agentId);

    private static string Skills(string uuid, string ts = T) =>
        Att(new { type = "skill_listing", isInitial = true, names = new[] { "ä", "b" }, content = "- ä\n- b: Text" }, uuid, ts);

    private static string Agents(string uuid, string ts = T) => Att(new
    {
        type = "agent_listing_delta", isInitial = true, addedTypes = new[] { "x" }, addedLines = new[] { "- x: Beschreibung (Tools: All)" },
        builtInTypes = Array.Empty<string>(), builtInPluginTypes = Array.Empty<string>(),
    }, uuid, ts);

    /// <summary>Art, die der Zähler nicht auswertet.</summary>
    private static string Foreign(string uuid) => Att(new { type = "hook_success", hookEvent = "Stop", content = Persisted }, uuid);

    private static void Write(string path, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", Utf8);
    }

    private static void Append(string path, params string[] lines) => File.AppendAllText(path, string.Join("\n", lines) + "\n", Utf8);

    private static void Times(string path, int hoursAgo)
    {
        var at = DateTime.UtcNow.AddHours(-hoursAgo);
        File.SetLastWriteTimeUtc(path, at);
        File.SetCreationTimeUtc(path, at);
    }

    // ------------------------------------------------------------------ Lauf und Auswertung

    private CatalogScanSummary Scan(StatsStore? store = null, TimeZoneInfo? zone = null) =>
        StatsScanner.ScanProject(store ?? _store, Projects, Proj, [Ablage], _ => { }, CancellationToken.None, null,
            zone ?? TimeZoneInfo.Utc, null);

    private HintFacts Facts(StatsStore? store = null) => (store ?? _store).HintFacts(new DateOnly(2026, 1, 1));

    /// <summary>Alle Vorkommen als „Regel|Gegenstand|Tag=Zahl …|Zahlen“ in fester Folge.</summary>
    private static string[] Counts(HintFacts f) => f.Counts
        .Select(c => $"{c.Dir}|{c.Rule}|{c.Subject.Replace('\u001f', '+')}|{string.Join(",", c.Days.Select(d => $"{d.Day:yyyy-MM-dd}={d.Count}"))}|"
            + (c.Numbers is { } n ? $"{n.Value}/{n.Limit}/{n.Unit}" : "-"))
        .Order(StringComparer.Ordinal).ToArray();

    private static HintCount One(HintFacts f, string rule) => Assert.Single(f.Counts, c => c.Rule == rule);

    private static HintStandFact Stand(HintFacts f, string kind) => Assert.Single(f.Stands, s => s.Kind == kind);

    /// <summary>Alle Zahlen der Übersicht als Text (die Statistik von heute).</summary>
    private static string Totals(StatsStore store)
    {
        var o = store.Overview(new DateOnly(2026, 1, 1));
        return JsonSerializer.Serialize(new { o.Sessions, o.Usage, o.Context, o.Tools, o.Runs });
    }

    private StatsStore Second(string name) => StatsStore.Open(StatsPaths.ForTesting(_tmp.Combine(name)), out _, out _);

    // ------------------------------------------------------------------ je Regel

    [Fact]
    public void Je_Regel_ein_Vorkommen_mit_Projekt_Tag_und_Zahlen()
    {
        Write(Claude("S1.jsonl"),
            Answer("m1"),
            Hook("h1", T, "kurz", Persisted), Hook("h2", Later, Persisted, Persisted),
            Nested("n1"), Nested("n2", "C:/Projekt/SUB/claude.md", Later),
            ReadCall("t1", @"C:\Projekt\src\groß.cs"), Result("t1", "Zeilen", "r1"), Notice("t1", "b1"),
            ReadCall("t2", @"D:\anderswo\b.md"), Result("t2", TooLarge, "r2", error: true),
            Call("t3", "mcp__docs__suche", new { q = "x" }), Result("t3", Persisted, "r3"),
            Call("t4", "mcp__docs__suche", new { q = "y" }), Result("t4", McpSaved, "r4", ts: Later));

        Scan();

        Assert.Equal(
        [
            @"C--Projekt|H10|docs/suche|2026-11-20=1,2026-11-21=1|-",
            @"C--Projekt|H2|SessionStart+SessionStart:startup|2026-11-20=1,2026-11-21=2|-",
            @"C--Projekt|H3|C:/Projekt/SUB/claude.md|2026-11-20=1,2026-11-21=1|-",
            @"C--Projekt|H9|C:\Projekt\src\groß.cs|2026-11-20=1|28544/25000/token",
            @"C--Projekt|H9|D:\anderswo\b.md|2026-11-20=1|35464/25000/token",
        ], Counts(Facts()));
        Assert.Equal(DateTimeOffset.Parse(Later), One(Facts(), "H2").LastAt);
        Assert.Equal(D2, One(Facts(), "H10").LastDay);
    }

    [Fact]
    public void Mehrere_Ergebnisse_in_einer_Zeile_zaehlen_je_Aufruf()
    {
        object Block(string id) => new { tool_use_id = id, type = "tool_result", content = Persisted };
        Write(Claude("S1.jsonl"), Call("t1", "mcp__docs__suche", new { q = "x" }), Call("t2", "mcp__docs__suche", new { q = "y" }),
            Call("t3", "Bash", new { command = "x" }),
            StatsLines.J(new
            {
                parentUuid = "p1", type = "user", uuid = "r1", timestamp = T, cwd = Cwd,
                message = new { role = "user", content = new[] { Block("t1"), Block("t2"), Block("t3") } },
            }));
        Scan();
        Assert.Equal([new HintDay(D1, 2)], One(Facts(), "H10").Days);
    }

    [Fact]
    public void Tag_in_der_Zeitzone_des_Laufs()
    {
        Write(Claude("S1.jsonl"), Hook("h1", "2026-11-20T23:30:00.000Z", Persisted));
        Scan(zone: TimeZoneInfo.CreateCustomTimeZone("plus1", TimeSpan.FromHours(1), "plus1", "plus1"));
        Assert.Equal([new HintDay(D2, 1)], One(Facts(), "H2").Days);
    }

    [Fact]
    public void Staende_je_Art_mit_Sitzung_Zeitpunkt_Version_und_nur_Zahlen_und_Namen()
    {
        Write(Claude("S1.jsonl"), Instructions("i1", content: "GEHEIM-Kanarie\nzwei\n"), Skills("s1"), Agents("a1"), Answer("m1"));

        Scan();

        var f = Facts();
        Assert.Equal(["agents", "instructions", "skills"], f.Stands.Select(s => s.Kind).Order(StringComparer.Ordinal));
        Assert.All(f.Stands, s => Assert.Equal((Proj, "S1", DateTimeOffset.Parse(T)), (s.Dir, s.SessionId, s.At)));
        Assert.DoesNotContain("GEHEIM", string.Concat(f.Stands.Select(s => s.Data)));
        var instructions = HintStandData.FromJson(Stand(f, "instructions").Data)!;
        Assert.Equal(("2.1.300", "instructions"), (instructions.Version, instructions.Stand.Kind));
        Assert.Equal(new HintFile(@"C:\Projekt\CLAUDE.md", "Project", 20, 2, false, null), Assert.Single(instructions.Stand.Files));
        var skills = HintStandData.FromJson(Stand(f, "skills").Data)!.Stand;
        Assert.Equal((2, 1), (skills.Total, skills.Count));
        Assert.Equal(["ä"], skills.Names);
        var agents = HintStandData.FromJson(Stand(f, "agents").Data)!.Stand;
        Assert.Equal((1, 1, 3L), (agents.Total, agents.Count, agents.Tokens));
        Assert.Equal((Opus, 100L), (Stand(f, "agents").FirstModel, Stand(f, "agents").ContextMax));
        Assert.Empty(f.Counts);
    }

    [Fact]
    public void HintStandData_hin_und_zurueck_und_unvollstaendig_ergibt_null()
    {
        var data = new HintStandData(null, new HintStand("instructions",
            [new HintFile(@"C:\ä\MEMORY.md", "AutoMem", 7, 3, true, new HintNumbers(260, null, "lines"))], 4, 5, ["n"], 6));

        var json = data.ToJson();
        var back = HintStandData.FromJson(json)!;

        Assert.Contains("\"memoryCut\":true", json);   // Web-Vorgaben (camelCase)
        Assert.Null(back.Version);
        Assert.Equal(data.Stand.Files[0], Assert.Single(back.Stand.Files));
        Assert.Equal(("instructions", 4, 5, 6L), (back.Stand.Kind, back.Stand.Total, back.Stand.Count, back.Stand.Tokens));
        Assert.Equal(["n"], back.Stand.Names);
        Assert.Equal(json, back.ToJson());
        foreach (var bad in new[]
                 {
                     null, "", "{", "null", "[]", "{}", """{"version":"1"}""", """{"stand":null}""", """{"stand":{"kind":"skills"}}""",
                     """{"stand":{"kind":"skills","files":[null],"names":[]}}""", """{"stand":{"kind":"skills","files":[],"names":[null]}}""",
                     """{"stand":{"kind":"skills","files":[{"type":"x"}],"names":[]}}""", """{"stand":{"files":[],"names":[]}}""",
                     """{"stand":{"kind":7,"files":[],"names":[]}}""", "\"\uD800\"",   // zuletzt: einsames Ersatzzeichen
                 })
            Assert.Null(HintStandData.FromJson(bad));
    }

    // ------------------------------------------------------------------ Werkzeug und Pfad aus dem Aufruf

    [Theory]
    [InlineData(@"C:\Projekt\src\a.cs", @"C:\Projekt\src\a.cs", "src/a.cs")]      // im Speicher relativ zum cwd
    [InlineData("c:/projekt/src/a.cs", @"C:\Projekt\src\a.cs", "src/a.cs")]       // andere Schreibweise, auch relativ
    [InlineData(@"D:\anderswo\b.md", @"D:\anderswo\b.md", @"D:\anderswo\b.md")]   // außerhalb: der volle Pfad
    public void Aufruf_im_frueheren_Stueck_Teilansicht_im_naechsten(string called, string expected, string stored)
    {
        // laufende Sitzung, der Lauf endet zwischen Aufruf und Teilansicht
        var path = Claude("S1.jsonl");
        Write(path, ReadCall("t1", called), ReadCall("t2", called), Call("t3", "mcp__docs__suche", new { q = "x" }),
            Call("t4", "Bash", new { command = "x" }));
        Scan();
        Assert.Equal(("tool", "Read", stored), _store.UseOf(Proj, "t1"));
        Assert.Empty(Facts().Counts);

        Append(path, Notice("t1", "b1"), Result("t2", TooLarge, "r2", error: true), Result("t3", Persisted, "r3"), Result("t4", Persisted, "r4"));
        Scan();

        Assert.Equal(["C--Projekt|H10|docs/suche|2026-11-20=1|-", $"C--Projekt|H9|{expected}|2026-11-20=2|35464/25000/token"], Counts(Facts()));

        // in einem Stück gelesen: dasselbe Vorkommen (gleicher gefalteter Pfad)
        using var whole = Second("stats-ganz");
        Scan(whole);
        Assert.Equal(expected, One(Facts(whole), "H9").Subject, ignoreCase: true);
        Assert.Equal([new HintDay(D1, 2)], One(Facts(whole), "H9").Days);
    }

    [Fact]
    public void Relativer_Pfad_gilt_zum_cwd_der_Zeile_und_ohne_cwd_zaehlt_nichts()
    {
        var path = Claude("S1.jsonl");
        Write(path, ReadCall("t1", @"C:\Projekt\src\a.cs"), ReadCall("t2", @"C:\Projekt\src\b.cs"), ReadCall("t3", @"C:\Projekt\src\c.cs"));
        Scan();
        Append(path, Notice("t1", "b1", cwd: @"E:\Wurzel\"), Notice("t2", "b2", cwd: null), Notice("t3", "b3", cwd: "relativ"),
            Result("t2", TooLarge, "r2", error: true, cwd: null), Result("t3", TooLarge, "r3", error: true, cwd: @"E:\"));
        Scan();

        Assert.Equal([@"E:\src\c.cs", @"E:\Wurzel\src\a.cs"], Facts().Counts.Select(c => c.Subject).Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Pfade_ausserhalb_der_Pfadregel_zaehlen_nicht()
    {
        // UrlPolicy.CheckLocalPath: Netz- und Gerätepfade, laufwerksrelative Pfade; nie ein Zugriff auf die Datei
        string[] paths = [@"\\server\x\a.md", "//server/x/a.md", @"\\?\C:\x\a.md", "C:a.md", "/c/x/a.md", @"C:\x\NUL\.", " "];
        var lines = new List<string>();
        for (var i = 0; i < paths.Length; i++)
        {
            lines.Add(ReadCall("t" + i, paths[i]));
            lines.Add(Notice("t" + i, "b" + i));
        }
        lines.Add(ReadCall("ok", "sub/../a~1.md"));   // relativ: zum cwd des Aufrufs desselben Dateilaufs
        lines.Add(Notice("ok", "b-ok", cwd: null));
        var path = Claude("S1.jsonl");
        Write(path, [.. lines]);
        Scan();
        Assert.Equal([@"C:\Projekt\a~1.md"], Facts().Counts.Select(c => c.Subject));
    }

    [Fact]
    public void Gleiche_Woerter_bei_einem_anderen_Werkzeug_ergeben_nichts()
    {
        Write(Claude("S1.jsonl"),
            Call("t1", "Bash", new { command = "x" }), Result("t1", TooLarge, "r1", error: true), Notice("t1", "b1"),
            Call("t2", "Bash", new { command = "y" }), Result("t2", Persisted, "r2"),
            ReadCall("t3", @"C:\Projekt\a.md"), Result("t3", Persisted, "r3"),
            ReadCall("t4", @"C:\Projekt\b.md"), Result("t4", TooLarge, "r4", error: false),   // gelesene Datei mit diesem Text, kein Fehler
            Call("t5", "mcp__docs__Read", new { file_path = @"C:\Projekt\c.md" }), Result("t5", TooLarge, "r5", error: true), Notice("t5", "b5"),
            Call("t6", "Agent", new { subagent_type = "x", prompt = "y" }), Result("t6", Persisted, "r6"),
            Call("t7", "Skill", new { skill = "Read" }), Result("t7", TooLarge, "r7", error: true),
            Call("t8", "Read", new { x = 1 }), Notice("t8", "b8"));   // ohne Datei
        Scan();
        Assert.Empty(Facts().Counts);
    }

    [Fact]
    public void H9_nur_fuer_Read_auch_wenn_der_Speicher_zu_einem_anderen_Aufruf_eine_Datei_kennt()
    {
        StatsToolUseRow Use(string id, string kind, string key) => new(id, "S0", D1, kind, key, "a.md", false, false);
        _store.Commit(new StatsBatch(Proj, [], [], [], [Use("t1", "tool", "Write"), Use("t2", "mcp", "Read"), Use("t3", "tool", "Read")], [], [], []));
        Write(Claude("S1.jsonl"), Answer("m1"), Notice("t1", "b1"), Notice("t2", "b2"), Notice("t3", "b3"),
            Result("t1", TooLarge, "r1", error: true), Result("t2", TooLarge, "r2", error: true));
        Scan();
        Assert.Equal([@"C--Projekt|H9|C:\Projekt\a.md|2026-11-20=1|28544/25000/token"], Counts(Facts()));
    }

    [Fact]
    public void Ohne_bekannten_Aufruf_nichts()
    {
        Write(Claude("S1.jsonl"), Answer("m1"), Notice("fremd", "b1"), Notice(null, "b2"), Notice("", "b3"),
            Result("fremd", TooLarge, "r1", error: true), Result("fremd", Persisted, "r2"));
        Assert.Equal(1, Scan().NewRefs);
        Assert.Empty(Facts().Counts);
    }

    [Fact]
    public void Ohne_uuid_oder_Zeitstempel_zaehlt_nichts()
    {
        Write(Claude("S1.jsonl"), ReadCall("t1", @"C:\Projekt\a.md"),
            Notice("t1", null), Notice("t1", "", T), Notice("t1", "b1", ts: null), Notice("t1", "b2", ts: "kein Datum"),
            Result("t1", TooLarge, null, error: true), Result("t1", TooLarge, "r1", error: true, ts: null),
            Att(new { type = "instructions", files = Array.Empty<object>() }, null), Att(new { type = "instructions", files = Array.Empty<object>() }, "i1", null));
        Scan();
        Assert.Empty(Facts().Counts);
        Assert.Empty(Facts().Stands);
    }

    // ------------------------------------------------------------------ Forks und Kopien

    [Fact]
    public void Fork_mit_denselben_uuid_zaehlt_einmal_und_erst_eine_spaetere_Zeile_ersetzt_den_Stand()
    {
        string[] original =
        [
            Instructions("i1", content: "kurz"), Answer("m1"), Hook("h1", T, Persisted), Nested("n1"),
            ReadCall("t1", @"C:\Projekt\a.md"), Notice("t1", "b1"), Call("t2", "mcp__docs__suche", new { q = "x" }), Result("t2", Persisted, "r2"),
        ];
        Write(Claude("S1.jsonl"), original);
        Times(Claude("S1.jsonl"), 5);
        Scan();
        var counts = Counts(Facts());
        Assert.Equal(4, counts.Length);

        Write(Claude("S2.jsonl"), original);   // Fork: dieselben Zeilen in einer neuen Sitzung
        Times(Claude("S2.jsonl"), 1);
        Scan();
        Assert.Equal(counts, Counts(Facts()));
        Assert.Equal(("S1", DateTimeOffset.Parse(T)), (Stand(Facts(), "instructions").SessionId, Stand(Facts(), "instructions").At));

        // eine frühere Zeile der Kopie ändert nichts, eine spätere ersetzt; die Fortsetzung zählt nur ihr Neues
        Append(Claude("S2.jsonl"), Instructions("i0", "2026-11-19T10:00:00.000Z", "frueher"), Instructions("i2", Later, "eins\nzwei\ndrei"),
            Hook("h2", Later, Persisted));
        Scan();
        var stand = Stand(Facts(), "instructions");
        Assert.Equal(("S2", DateTimeOffset.Parse(Later)), (stand.SessionId, stand.At));
        Assert.Equal(3, HintStandData.FromJson(stand.Data)!.Stand.Files[0].Lines);
        Assert.Equal([new HintDay(D1, 1), new HintDay(D2, 1)], One(Facts(), "H2").Days);

        // im selben Durchgang gelesen (neuer Speicher): dasselbe Ergebnis
        using var fresh = Second("stats-neu");
        Scan(fresh);
        Assert.Equal(Counts(Facts()), Counts(Facts(fresh)));
        Assert.Equal(stand, Stand(Facts(fresh), "instructions"));
    }

    [Fact]
    public void Rohkopie_und_Zip_derselben_Datei_zaehlen_einmal()
    {
        string[] main =
        [
            Instructions("i1"), Answer("m1"), Hook("h1", T, Persisted), ReadCall("t1", @"C:\Projekt\a.md"), Notice("t1", "b1"),
        ];
        string[] agent = [Answer("a1"), Nested("n1", agentId: "x", sidechain: true)];
        Write(Claude("S1.jsonl"), main);
        Write(Claude("S1", "subagents", "agent-x.jsonl"), agent);
        Scan();
        var before = Counts(Facts());
        Assert.Equal(3, before.Length);

        // Rohkopie mit geerbtem Lesestand: nur die neue Teilansicht, ihr Aufruf steht im schon gelesenen Teil
        Write(Copy("S1.jsonl"), [.. main, Result("t1", TooLarge, "r1", error: true)]);
        Write(Copy("S1", "subagents", "agent-x.jsonl"), agent);
        File.Delete(Claude("S1.jsonl"));
        Directory.Delete(Claude("S1"), recursive: true);
        Scan();
        Assert.Equal([new HintDay(D1, 2)], One(Facts(), "H9").Days);
        Assert.Equal(1, One(Facts(), "H2").Days.Sum(d => d.Count));
        Assert.Equal(1, One(Facts(), "H3").Days.Sum(d => d.Count));
        var afterCopy = Counts(Facts());
        var stand = Stand(Facts(), "instructions");
        Assert.Equal("S1", stand.SessionId);

        // gepackt: alles noch einmal ohne geerbten Stand der Rohkopie (gekürzter Anfang), der Speicher entdoppelt
        Directory.CreateDirectory(Path.Combine(Ablage, "gepackt"));
        using (var z = ZipFile.Open(Path.Combine(Ablage, "gepackt", "archiv-2026-11-01_2026-11-20.zip"), ZipArchiveMode.Create))
        {
            foreach (var (entry, lines) in new (string, string[])[]
                     {
                         ("C--Projekt/S1.jsonl", [Answer("m0"), .. main, Result("t1", TooLarge, "r1", error: true)]),
                         ("C--Projekt/S1/subagents/agent-x.jsonl", [Answer("a0"), .. agent]),
                     })
            {
                using var s = z.CreateEntry(entry).Open();
                s.Write(Utf8.GetBytes(string.Join("\n", lines) + "\n"));
            }
        }
        Directory.Delete(Copy(), recursive: true);
        Assert.Equal(2, Scan().NewRefs);   // m0 und a0: das Zip ist wirklich von vorn gelesen
        Assert.Equal(afterCopy, Counts(Facts()));
        Assert.Equal(stand, Stand(Facts(), "instructions"));
    }

    [Fact]
    public void Datei_gekuerzt_und_von_vorn_gelesen_ohne_Doppel()
    {
        var path = Claude("S1.jsonl");
        Write(path, Answer("m1"), Hook("h1", T, Persisted), Nested("n1"), Answer("m2"), Answer("m3"));
        Scan();
        var before = Counts(Facts());
        Write(path, Answer("m1"), Hook("h1", T, Persisted), Nested("n1"));
        Scan();
        Assert.Equal(2, before.Length);
        Assert.Equal(before, Counts(Facts()));
    }

    // ------------------------------------------------------------------ Agenten und Sidechains

    [Fact]
    public void Agentenprotokolle_zaehlen_Vorkommen_aber_keinen_Stand()
    {
        Write(Claude("S1.jsonl"), Answer("m1"));
        Write(Claude("S1", "subagents", "agent-x.jsonl"),
            Instructions("i1", sidechain: true, agentId: "x"),
            Nested("n1", sidechain: true, agentId: "x"),
            Instructions("i2", sidechain: false),   // auch ohne isSidechain: die Datei ist ein Agentenprotokoll
            Answer("a1"), ReadCall("t1", @"C:\Projekt\a.md"), Notice("t1", "b1"),
            Call("t2", "mcp__docs__suche", new { q = "x" }), Result("t2", Persisted, "r2"), Hook("h1", T, Persisted));

        Scan();

        Assert.Empty(Facts().Stands);
        Assert.Equal(["H10", "H2", "H3", "H9"], Facts().Counts.Select(c => c.Rule).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Sidechain_Zeile_im_Hauptprotokoll_zaehlt_Vorkommen_aber_keinen_Stand()
    {
        Write(Claude("S1.jsonl"), Answer("m1"), Instructions("i1", sidechain: true), Nested("n1", sidechain: true));
        Scan();
        Assert.Empty(Facts().Stands);
        Assert.Equal([new HintDay(D1, 1)], One(Facts(), "H3").Days);
    }

    // ------------------------------------------------------------------ Lesestand, Sitzung, wartende Befehlszeile

    [Fact]
    public void Halbe_letzte_Zeile_zaehlt_erst_im_naechsten_Lauf()
    {
        var path = Claude("S1.jsonl");
        var line = Hook("h1", T, Persisted);
        Write(path, Answer("m1"), Instructions("i1", "2026-11-19T10:00:00.000Z"));
        File.AppendAllText(path, line[..^20], Utf8);
        Scan();
        Assert.Empty(Facts().Counts);
        File.AppendAllText(path, line[^20..], Utf8);   // ganz, aber ohne „\n“
        Scan();
        Assert.Empty(Facts().Counts);
        Assert.Equal(new FileInfo(path).Length - Utf8.GetByteCount(line), _store.FileState(@"claude:C--Projekt\S1.jsonl")!.Offset);
        File.AppendAllText(path, "\n", Utf8);
        Scan();
        Assert.Equal([new HintDay(D1, 1)], One(Facts(), "H2").Days);
        Assert.Equal(new FileInfo(path).Length, _store.FileState(@"claude:C--Projekt\S1.jsonl")!.Offset);
    }

    [Fact]
    public void Anhang_gibt_der_Sitzung_kein_cwd_und_legt_keine_Sitzung_an()
    {
        Write(Claude("S1.jsonl"), Instructions("i1", cwd: @"C:\Projekt\baum"), Hook("h1", T, Persisted), Answer("m1"));
        Write(Claude("S2.jsonl"), Instructions("i2", Later, cwd: @"C:\Projekt\baum"), Hook("h2", Later, Persisted));
        Assert.Equal(1, Scan().NewRefs);

        var session = Assert.Single(_store.Overview(new DateOnly(2026, 1, 1)).Sessions);
        Assert.Equal(("S1", Cwd), (session.Id, session.Cwd));
        Assert.Equal("S2", Stand(Facts(), "instructions").SessionId);
        Assert.Equal(new HintProject(Proj, Cwd), Assert.Single(Facts().Projects));
    }

    [Fact]
    public void Wartende_Befehlszeile_wartet_ueber_einen_Anhang_hinweg()
    {
        var path = Claude("S1.jsonl");
        Write(path, Answer("m1"), StatsLines.Command("mein-skill", "c1"), Hook("h1", T, Persisted), Instructions("i1"), Foreign("f1"));
        Scan();
        // der Lesestand bleibt am Anfang der Befehlszeile, die Hinweise dahinter zählen trotzdem schon – und nur einmal
        Assert.Equal(Utf8.GetByteCount(Answer("m1")) + 1, _store.FileState(@"claude:C--Projekt\S1.jsonl")!.Offset);
        Assert.Equal([new HintDay(D1, 1)], One(Facts(), "H2").Days);

        Append(path, Nested("n1"), StatsLines.Meta(new string('a', 400), parentUuid: "c1"), Answer("m2"));
        Assert.Equal(1, Scan().NewRefs);
        var skill = Assert.Single(_store.Overview(new DateOnly(2026, 1, 1)).Tools);
        Assert.Equal(("skill", "mein-skill", 1L, 100L, true), (skill.Kind, skill.Key, skill.Calls, skill.Est, skill.ByUser));
        Assert.Equal([new HintDay(D1, 1)], One(Facts(), "H2").Days);
        Assert.Equal([new HintDay(D1, 1)], One(Facts(), "H3").Days);
        Assert.Equal(new FileInfo(path).Length, _store.FileState(@"claude:C--Projekt\S1.jsonl")!.Offset);
    }

    // ------------------------------------------------------------------ Zahlen von heute, Stücke

    private static readonly string[] Mixed =
    [
        Instructions("i1", cwd: @"C:\Anders"), Skills("s1"), Agents("a1"), Foreign("f1"), Hook("h1", T, "x", Persisted),
        StatsLines.Command("mein-skill", "c1"), Foreign("f2"), Hook("h2", T, Persisted), StatsLines.Meta(new string('a', 400), parentUuid: "c1"),
        Answer("m1"), ReadCall("t1", @"C:\Projekt\src\a.cs"), Result("t1", "Zeilen", "r1"), Notice("t1", "b1"), Nested("n1"),
        ReadCall("t2", @"C:\Projekt\src\b.cs"), Result("t2", TooLarge, "r2", error: true), Foreign("f3"),
        Call("t3", "mcp__docs__suche", new { q = "x" }), Result("t3", Persisted, "r3"), Nested("n2", sidechain: true),
        Call("t4", "Bash", new { command = "x" }), Result("t4", Persisted, "r4"), Answer("m2", Later), Instructions("i2", Later, "neu"),
        Hook("h3", Later, Persisted, Persisted), Answer("m3", Later),
    ];

    [Fact]
    public void Keine_Zahl_der_Statistik_haengt_an_den_Anhangszeilen()
    {
        var path = Claude("S1.jsonl");
        Write(path, Mixed);
        Write(Claude("S1", "subagents", "agent-x.jsonl"), Nested("n9", agentId: "x"), Answer("a1"), Foreign("f9"));
        var with = Scan();
        Assert.Equal(5, Counts(Facts()).Length);
        Assert.Equal(3, Facts().Stands.Count);

        // dieselben Protokolle ohne jede Anhangszeile, in einem zweiten Speicher: dieselben Zahlen und neuen Antworten
        using var without = Second("stats-ohne");
        Write(path, [.. Mixed.Where(l => !l.Contains("\"attachment\":", StringComparison.Ordinal))]);
        Write(Claude("S1", "subagents", "agent-x.jsonl"), Answer("a1"));
        var plain = Scan(without);
        Assert.Equal(plain.NewRefs, with.NewRefs);
        Assert.Equal(Totals(without), Totals(_store));
        Assert.Equal(0, Scan(without).Files);
    }

    [Fact]
    public void Zeile_fuer_Zeile_gelesen_wie_in_einem_Stueck()
    {
        var path = Claude("S1.jsonl");
        Write(path, Mixed[0]);
        Scan();
        foreach (var line in Mixed[1..])
        {
            Append(path, line);
            Scan();
        }
        using var whole = Second("stats-ganz");
        Scan(whole);

        Assert.Equal(5, Counts(Facts()).Length);
        Assert.Equal(Counts(Facts(whole)), Counts(Facts()));
        Assert.Equal(Facts(whole).Stands, Facts().Stands);
        Assert.Equal(Totals(whole), Totals(_store));
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan());
    }

    [Fact]
    public void Abbruch_mitten_in_der_Datei_verliert_und_doppelt_keine_Hinweise()
    {
        const int count = 400;
        var path = Claude("S1.jsonl");
        Write(path, [.. Enumerable.Range(0, count).Select(i => Hook("h" + i, T, Persisted + new string('x', 300)))]);
        using (var cts = new CancellationTokenSource())
        {
            var lines = 0;
            var r = StatsScanner.ScanProject(_store, Projects, Proj, [Ablage], _ => { }, cts.Token, null, TimeZoneInfo.Utc,
                new StatsScanner.ScanProbe { Wrap = (_, s) => new CancelOnRead(s, () => { if (++lines > 1) cts.Cancel(); }) });
            Assert.True(r.Cancelled);
            Assert.InRange(One(Facts(), "H2").Days[0].Count, 1, count - 1);
        }
        Scan();
        Assert.Equal([new HintDay(D1, count)], One(Facts(), "H2").Days);
    }

    /// <summary>Meldet jedes Lesen (Abbruch mitten in einer Datei).</summary>
    private sealed class CancelOnRead(Stream inner, Action onRead) : Stream
    {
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
            if (inner.Position > TranscriptHead) onRead();
            return inner.Read(buffer, offset, Math.Min(count, 16 * 1024));
        }

        private const long TranscriptHead = 64;   // das Lesen des Anfangs (TranscriptFileScan.Open) zählt nicht

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
