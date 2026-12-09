// StatsStoreTests.cs – Speicher der Statistik stats.db
// Zweck: Entdoppeln je Projekt nach message.id (Streaming-Zeilen, Kopien in einer zweiten Sitzung, anderes Projekt), Berichtigung
//        aller Summen um den Unterschied, Kontext und Grundlast nur aus Hauptantworten, Werkzeuge mit Ergebnissen über Commits
//        hinweg, Agentenaufrufe nicht unter den Werkzeugen, Stufe über 100 000 Token, alte Tage mit day null und est = Zeichen ÷ 4 gerundet, Lesestand und Summen in einer Transaktion,
//        Öffnen mit Created/Existing/Rebuilt/SetAside und belegte Datei (busy_timeout 2000 ms).
// Stand: 2026-12-09
using System.Diagnostics;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsStoreTests
{
    private const string P1 = "F--Proj";
    private const string P2 = "F--Andere";
    private const string Opus = "claude-opus-5-5";
    private static readonly DateOnly D1 = new(2026, 11, 20);
    private static readonly DateOnly Recent = D1.AddDays(-40);
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);

    private static StatsUsage U(long input = 10, long w5 = 0, long w1h = 0, long read = 0, long output = 5) =>
        new(input, w5, w1h, read, output);

    private static StatsAnswerRow A(string key, string session = "s1", DateOnly? day = null, string? agent = null,
        string model = Opus, string? effort = "high", StatsUsage? usage = null, DateTimeOffset? at = null)
    {
        var u = usage ?? U();
        var inAgent = agent is not null;
        return new StatsAnswerRow(key, session, day ?? D1, !inAgent, inAgent, agent ?? "", model, StatsAnswerRow.TierOf(u), effort, u, at);
    }

    private static StatsToolUseRow Use(string id, string kind = "tool", string key = "Bash", string? file = null,
        string session = "s1", DateOnly? day = null, bool agent = false, bool byUser = false) =>
        new(id, session, day ?? D1, kind, key, file, agent, byUser);

    private static StatsBatch B(string project = P1, IReadOnlyList<StatsAnswerRow>? answers = null,
        IReadOnlyList<StatsToolUseRow>? uses = null, IReadOnlyList<StatsToolResult>? results = null,
        IReadOnlyList<StatsAgentFile>? agentFiles = null, IReadOnlyList<(string ToolUseId, string AgentType)>? agentCalls = null,
        IReadOnlyList<(string SessionId, string? Cwd)>? sessions = null,
        IReadOnlyList<(string Source, CatalogFileState State)>? files = null) =>
        new(project, files ?? [], sessions ?? [], answers ?? [], uses ?? [], results ?? [], agentFiles ?? [], agentCalls ?? []);

    private static string DbPath(TempDir tmp) => StatsPaths.ForTesting(tmp.Combine("stats"));

    private static StatsStore Open(TempDir tmp) => StatsStore.Open(DbPath(tmp), out _, out _);

    private static string SessionOf(StatsOverview o, int s) => o.Sessions[s].Id;

    private static StatsOverviewUsage UsageRow(StatsOverview o, string session, string kind, string key, string model = Opus, int tier = 0) =>
        UsageOn(o, session, kind, key, D1, model, tier);

    private static StatsOverviewUsage UsageOn(StatsOverview o, string session, string kind, string key, DateOnly? day,
        string model = Opus, int tier = 0) =>
        Assert.Single(o.Usage, u => SessionOf(o, u.S) == session && u.Kind == kind && u.Key == key && u.Model == model &&
                                    u.Tier == tier && u.Day == day);

    private static StatsOverviewTool ToolRow(StatsOverview o, string kind, string key, bool agent = false, bool byUser = false,
        string session = "s1") =>
        Assert.Single(o.Tools, t => SessionOf(o, t.S) == session && t.Kind == kind && t.Key == key && t.Agent == agent &&
                                    t.ByUser == byUser);

    private static void Execute(string dbPath, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(string dbPath, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    // ------------------------------------------------------------------ Pfade

    [Fact]
    public void Pfade_der_Statistik()
    {
        Assert.Equal("stats.db", StatsPaths.FileName);
        Assert.Equal(@"C:\Users\x\AppData\Local\ClaudeCockpit\stats\stats.db", StatsPaths.Default(@"C:\Users\x\AppData\Local"));
        Assert.Equal(@"C:\Temp\Cockpit Prüfung\stats-data\stats.db", StatsPaths.ForTesting(@"C:\Temp\Cockpit Prüfung\stats-data"));
        Assert.Throws<ArgumentException>(() => StatsPaths.Default(" "));
        Assert.Throws<ArgumentException>(() => StatsPaths.ForTesting(""));
    }

    // ------------------------------------------------------------------ Entdoppeln

    [Fact]
    public void Neue_Antwort_zaehlt_einmal()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var a = A("msg_1", usage: U(input: 100, w5: 20, w1h: 10, read: 300, output: 50), at: T0);

        // zwei Streaming-Zeilen derselben Antwort im selben Stück
        Assert.Equal(new StatsCommitResult(1, 0), store.Commit(B(answers: [a, a], sessions: [("s1", @"F:\Proj")])));

        var o = store.Overview(Recent);
        Assert.Equal(Recent, o.RecentFrom);
        Assert.Equal(new StatsOverviewSession("s1", @"F:\Proj", 430, D1, T0), Assert.Single(o.Sessions));
        Assert.Equal(new StatsOverviewUsage(0, D1, "all", "main", Opus, 0, 1, 100, 20, 10, 300, 50), UsageRow(o, "s1", "all", "main"));
        Assert.Equal(new StatsOverviewUsage(0, D1, "effort", "high", Opus, 0, 1, 100, 20, 10, 300, 50), UsageRow(o, "s1", "effort", "high"));
        Assert.Equal(2, o.Usage.Count);   // Hauptantwort: keine Zeile „agent“
        Assert.Equal(new StatsOverviewContext(0, D1, 1, 430, 430), Assert.Single(o.Context));
        Assert.Empty(o.Tools);
        Assert.Empty(o.Runs);
    }

    [Fact]
    public void Gleiche_message_id_gleiche_Werte_nichts()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var a = A("msg_1", usage: U(input: 100, read: 900, output: 30), at: T0);
        store.Commit(B(answers: [a]));
        var before = store.Overview(Recent);

        // dieselbe Zeile in einem späteren Durchgang (etwa nach einem Lesen von vorn)
        Assert.Equal(new StatsCommitResult(0, 0), store.Commit(B(answers: [a])));
        Assert.Equal(new StatsCommitResult(0, 0), store.Commit(B(answers: [a with { At = T0.AddMinutes(5) }])));

        var after = store.Overview(Recent);
        Assert.Equal(before.Sessions, after.Sessions);
        Assert.Equal(before.Usage, after.Usage);
        Assert.Equal(before.Context, after.Context);
    }

    [Fact]
    public void Spaetere_Zeile_berichtigt_alle_Summen_um_den_Unterschied()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(answers:
        [
            A("msg_1", usage: U(input: 100, read: 900, output: 10)),             // Kontext 1000, erste Hauptantwort
            A("msg_2", usage: U(input: 50, output: 5)),                          // Kontext 50
            A("msg_3", agent: "pruefer", usage: U(input: 7, output: 3)),         // Agent
        ]));

        // späterer Durchgang: msg_1 mit mehr Ausgabe und weniger Kontext, msg_3 mit mehr Ausgabe, msg_2 mit anderem Effort
        var r = store.Commit(B(answers:
        [
            A("msg_1", usage: U(input: 100, read: 700, output: 40)),
            A("msg_3", agent: "pruefer", usage: U(input: 7, output: 13)),
            A("msg_2", effort: "max", usage: U(input: 50, output: 5)),
        ]));
        Assert.Equal(new StatsCommitResult(0, 3), r);

        var o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewUsage(0, D1, "all", "main", Opus, 0, 2, 150, 0, 0, 700, 45), UsageRow(o, "s1", "all", "main"));
        Assert.Equal(new StatsOverviewUsage(0, D1, "all", "agent", Opus, 0, 1, 7, 0, 0, 0, 13), UsageRow(o, "s1", "all", "agent"));
        Assert.Equal(new StatsOverviewUsage(0, D1, "agent", "pruefer", Opus, 0, 1, 7, 0, 0, 0, 13), UsageRow(o, "s1", "agent", "pruefer"));
        Assert.Equal(new StatsOverviewUsage(0, D1, "effort", "high", Opus, 0, 2, 107, 0, 0, 700, 53), UsageRow(o, "s1", "effort", "high"));
        Assert.Equal(new StatsOverviewUsage(0, D1, "effort", "max", Opus, 0, 1, 50, 0, 0, 0, 5), UsageRow(o, "s1", "effort", "max"));
        Assert.Equal(5, o.Usage.Count);
        // Summe um den Unterschied (850), Anfragen gleich, der Höchstwert sinkt nicht
        Assert.Equal(new StatsOverviewContext(0, D1, 2, 850, 1000), Assert.Single(o.Context));
        Assert.Equal(800, Assert.Single(o.Sessions).Baseline);   // die Grundlast folgt der letzten Zeile

        // noch einmal dieselbe letzte Zeile: nichts; eine höhere hebt den Höchstwert
        Assert.Equal(new StatsCommitResult(0, 0), store.Commit(B(answers: [A("msg_1", usage: U(input: 100, read: 700, output: 40))])));
        Assert.Equal(new StatsCommitResult(0, 1), store.Commit(B(answers: [A("msg_1", usage: U(input: 100, read: 1100, output: 40))])));
        o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewContext(0, D1, 2, 1250, 1200), Assert.Single(o.Context));
        Assert.Equal(1200, Assert.Single(o.Sessions).Baseline);
    }

    [Fact]
    public void Berichtigung_im_selben_Commit_zaehlt_die_letzte_Zeile_einmal()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);

        // zwei Zeilen derselben message.id im selben Stück: die zweite hebt den Prompt über 100 000
        store.Commit(B(answers:
        [
            A("msg_1", usage: U(input: 100, output: 5), at: T0),
            A("msg_1", usage: U(input: 100, read: 200_000, output: 5), at: T0),
        ]));

        var o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewUsage(0, D1, "all", "main", Opus, 1, 1, 100, 0, 0, 200_000, 5), UsageRow(o, "s1", "all", "main", tier: 1));
        Assert.Equal(2, o.Usage.Count);
        Assert.DoesNotContain(o.Usage, u => u.Tier == 0);
        Assert.Equal(new StatsOverviewContext(0, D1, 1, 200_100, 200_100), Assert.Single(o.Context));
        Assert.Equal(200_100, Assert.Single(o.Sessions).Baseline);
    }

    [Fact]
    public void Wechsel_des_Modells_durch_spaetere_Zeile_verschiebt_die_Summe()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        const string Sonnet = "claude-sonnet-5-5";
        store.Commit(B(answers: [A("msg_1", usage: U(input: 100, output: 5))]));

        Assert.Equal(new StatsCommitResult(0, 1), store.Commit(B(answers: [A("msg_1", model: Sonnet, usage: U(input: 100, output: 5))])));

        var o = store.Overview(Recent);
        Assert.Equal(1, UsageRow(o, "s1", "all", "main", Sonnet).Answers);
        Assert.Equal(1, UsageRow(o, "s1", "effort", "high", Sonnet).Answers);
        Assert.DoesNotContain(o.Usage, u => u.Model == Opus);   // nichts doppelt, keine leere Zeile
        Assert.Equal(2, o.Usage.Count);
        Assert.Equal(new StatsOverviewContext(0, D1, 1, 100, 100), Assert.Single(o.Context));
    }

    [Fact]
    public void Stufenwechsel_einer_Agentenantwort_verschiebt_alle_ihre_Zeilen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(answers: [A("msg_a", agent: "pruefer", usage: U(input: 50_000, output: 5))]));

        Assert.Equal(new StatsCommitResult(0, 1),
            store.Commit(B(answers: [A("msg_a", agent: "pruefer", usage: U(input: 150_000, output: 5))])));

        var o = store.Overview(Recent);
        Assert.Equal(1, UsageRow(o, "s1", "all", "agent", tier: 1).Answers);
        Assert.Equal(1, UsageRow(o, "s1", "agent", "pruefer", tier: 1).Answers);
        Assert.Equal(1, UsageRow(o, "s1", "effort", "high", tier: 1).Answers);
        Assert.DoesNotContain(o.Usage, u => u.Tier == 0);
        Assert.Equal(3, o.Usage.Count);
        Assert.Empty(o.Context);   // Agenten haben keinen Kontext der Hauptsitzung
    }

    [Fact]
    public void Dateischluessel_ohne_Gross_Kleinschreibung_mit_erster_Schreibweise()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(uses: [Use("t1", key: "Read", file: @"src\A.cs"), Use("t2", key: "Read", file: @"SRC\a.cs"),
                              Use("t5", key: "Read", file: @"Prüfung\Ä.txt")]));
        // zweite Sitzung, späterer Commit, andere Schreibweise; das Ergebnis gehört zum zweiten Aufruf
        store.Commit(B(uses: [Use("t3", key: "Read", file: @"src\a.CS", session: "s2"), Use("t6", key: "Read", file: @"PRÜFUNG\ä.txt")],
            results: [new StatsToolResult("t2", 400, 0), new StatsToolResult("t3", 40, 0)]));

        var o = store.Overview(Recent);
        var s1 = Assert.Single(o.Tools, t => SessionOf(o, t.S) == "s1" && t.Kind == "file" && t.Key == @"src\A.cs");
        Assert.Equal(2, s1.Calls);
        Assert.Equal(100, s1.Est);
        Assert.Equal(1, Assert.Single(o.Tools, t => SessionOf(o, t.S) == "s2" && t.Kind == "file" && t.Key == @"src\A.cs").Calls);
        Assert.Equal(2, Assert.Single(o.Tools, t => t.Kind == "file" && t.Key == @"Prüfung\Ä.txt").Calls);   // nicht nur ASCII
        Assert.Equal(3, o.Tools.Count(t => t.Kind == "file"));
        // der Werkzeugname faltet nicht
        Assert.Equal(4, ToolRow(o, "tool", "Read").Calls);
    }

    [Fact]
    public void Gleiche_message_id_in_zweiter_Sitzung_desselben_Projekts_zaehlt_nicht()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(answers: [A("msg_1", usage: U(input: 500, output: 20), at: T0)], sessions: [("s1", @"F:\Proj")]));

        // fortgesetzte Sitzung s2 mit der Kopie von msg_1 (anderer Tag und Zeitstempel) und einer neuen Antwort
        var copyDay = D1.AddDays(3);
        var r = store.Commit(B(sessions: [("s2", @"F:\Proj")], answers:
        [
            A("msg_1", session: "s2", day: copyDay, usage: U(input: 500, output: 20), at: T0.AddDays(3)),
            A("msg_9", session: "s2", day: copyDay, usage: U(input: 700, output: 1), at: T0.AddDays(3).AddMinutes(1)),
        ]));
        Assert.Equal(new StatsCommitResult(1, 0), r);

        var o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewUsage(0, D1, "all", "main", Opus, 0, 1, 500, 0, 0, 0, 20), UsageRow(o, "s1", "all", "main"));
        Assert.Equal(new StatsOverviewUsage(1, copyDay, "all", "main", Opus, 0, 1, 700, 0, 0, 0, 1), UsageOn(o, "s2", "all", "main", copyDay));
        Assert.DoesNotContain(o.Usage, u => SessionOf(o, u.S) == "s2" && u.Day == D1);
        Assert.Equal(new StatsOverviewSession("s1", @"F:\Proj", 500, D1, T0), o.Sessions[0]);
        // Grundlast und letzte Antwort von s2 kommen aus msg_9, nicht aus der Kopie
        Assert.Equal(new StatsOverviewSession("s2", @"F:\Proj", 700, copyDay, T0.AddDays(3).AddMinutes(1)), o.Sessions[1]);
        Assert.Equal(new StatsOverviewContext(0, D1, 1, 500, 500), Assert.Single(o.Context, c => c.S == 0));
        Assert.Equal(new StatsOverviewContext(1, copyDay, 1, 700, 700), Assert.Single(o.Context, c => c.S == 1));

        // weicht die Kopie ab, berichtigt sie die erste Zählung, nicht s2
        Assert.Equal(new StatsCommitResult(0, 1),
            store.Commit(B(answers: [A("msg_1", session: "s2", day: copyDay, usage: U(input: 500, output: 60))])));
        o = store.Overview(Recent);
        Assert.Equal(60, UsageRow(o, "s1", "all", "main").Out);
        Assert.Equal(1, UsageOn(o, "s2", "all", "main", copyDay).Out);
    }

    [Fact]
    public void Gleiche_message_id_in_anderem_Projekt_zaehlt()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(P1, answers: [A("msg_1", usage: U(input: 500, output: 20))]));
        Assert.Equal(new StatsCommitResult(1, 0), store.Commit(B(P2, answers: [A("msg_1", session: "s7", usage: U(input: 500, output: 20))])));
        // Groß-/Kleinschreibung des Projektordners zählt nicht (Windows)
        Assert.Equal(new StatsCommitResult(0, 0), store.Commit(B(P2.ToUpperInvariant(), answers: [A("msg_1", session: "s7", usage: U(input: 500, output: 20))])));

        var o = store.Overview(Recent);
        Assert.Equal(1, UsageRow(o, "s1", "all", "main").Answers);
        Assert.Equal(1, UsageRow(o, "s7", "all", "main").Answers);
        Assert.Equal(2, o.Context.Count);
    }

    // ------------------------------------------------------------------ Kontext

    [Fact]
    public void Kontext_nur_Hauptantworten_Summe_und_Hoechstwert()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(answers:
        [
            A("m1", usage: U(input: 100)),
            A("m2", usage: U(input: 20, w5: 30, w1h: 50, read: 200)),   // Kontext 300
            A("a1", agent: "Explore", usage: U(input: 5000)),            // Agent zählt nicht zum Kontext
            A("m3", usage: U(input: 200)),
            A("m4", day: D1.AddDays(1), usage: U(input: 50)),
        ]));

        var o = store.Overview(Recent);
        Assert.Equal(2, o.Context.Count);
        Assert.Equal(new StatsOverviewContext(0, D1, 3, 600, 300), Assert.Single(o.Context, c => c.Day == D1));
        Assert.Equal(new StatsOverviewContext(0, D1.AddDays(1), 1, 50, 50), Assert.Single(o.Context, c => c.Day == D1.AddDays(1)));
        // die Antworten des Agenten stehen trotzdem im Verbrauch
        Assert.Equal(5000, UsageRow(o, "s1", "all", "agent").Input);
        Assert.Equal(5000, UsageRow(o, "s1", "agent", "Explore").Input);
    }

    [Fact]
    public void Grundlast_erste_Hauptantwort_mit_Tag()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(answers:
        [
            A("a1", agent: "Plan", usage: U(input: 9000)),                 // Agent zuerst: keine Grundlast
            A("m1", day: D1.AddDays(1), usage: U(input: 400)),
            A("m2", day: D1.AddDays(2), usage: U(input: 900)),
        ]));
        store.Commit(B(answers: [A("m3", day: D1.AddDays(3), usage: U(input: 50))]));

        var s = Assert.Single(store.Overview(Recent).Sessions);
        Assert.Equal(400, s.Baseline);
        Assert.Equal(D1.AddDays(1), s.BaselineDay);
    }

    [Fact]
    public void Neue_Sitzung_nach_clear_eigene_Grundlast()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(answers: [A("m1", usage: U(input: 30_000)), A("m2", usage: U(input: 80_000))]));
        // nach /clear: neue Sitzung im selben Projekt
        store.Commit(B(answers: [A("m3", session: "s2", day: D1.AddDays(1), usage: U(input: 31_000))]));

        var o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewSession("s1", null, 30_000, D1, null), o.Sessions[0]);
        Assert.Equal(new StatsOverviewSession("s2", null, 31_000, D1.AddDays(1), null), o.Sessions[1]);
        Assert.Equal(new StatsOverviewContext(0, D1, 2, 110_000, 80_000), Assert.Single(o.Context, c => c.S == 0));
        Assert.Equal(new StatsOverviewContext(1, D1.AddDays(1), 1, 31_000, 31_000), Assert.Single(o.Context, c => c.S == 1));
    }

    [Fact]
    public void Sitzung_merkt_ersten_cwd_und_letzte_Antwort()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(sessions: [("s1", null)], answers: [A("m1", at: T0.AddMinutes(10))]));
        store.Commit(B(sessions: [("s1", @"F:\Proj"), ("s1", @"F:\Proj\sub")], answers: [A("m2", at: T0)]));
        store.Commit(B(sessions: [("s1", @"F:\Woanders")], answers: [A("m3", at: T0.AddMinutes(20)), A("m1", at: T0.AddHours(5))]));

        var s = Assert.Single(store.Overview(Recent).Sessions);
        Assert.Equal(@"F:\Proj", s.Cwd);                 // erster Wert bleibt
        Assert.Equal(T0.AddMinutes(20), s.Last);         // die späteste gezählte Antwort; die Wiederholung von m1 zählt nicht
    }

    // ------------------------------------------------------------------ Werkzeuge

    [Fact]
    public void Werkzeug_zaehlt_beim_Aufruf_Token_beim_Ergebnis_auch_im_naechsten_Commit()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(uses:
        [
            Use("toolu_1", key: "Read", file: @"src\a.cs"),
            Use("toolu_2", key: "Read", file: @"bild.png"),
            Use("toolu_3", kind: "skill", key: "brainstorming"),
            Use("u:abc", kind: "skill", key: "review", byUser: true),
            Use("toolu_4", kind: "mcp", key: "claude_ai_Notion/search", agent: true),
        ]));

        var o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewTool(0, D1, "tool", "Read", false, 2, 0, 0, false), ToolRow(o, "tool", "Read"));
        Assert.Equal(new StatsOverviewTool(0, D1, "file", @"src\a.cs", false, 1, 0, 0, false), ToolRow(o, "file", @"src\a.cs"));
        Assert.Equal(1, ToolRow(o, "skill", "brainstorming").Calls);
        Assert.Equal(1, ToolRow(o, "skill", "review", byUser: true).Calls);
        Assert.Equal(1, ToolRow(o, "mcp", "claude_ai_Notion/search", agent: true).Calls);

        // Ergebnisse im nächsten Commit; beim Skill zwei verschiedene, die sich addieren
        store.Commit(B(results:
        [
            new StatsToolResult("toolu_1", 400, 0),
            new StatsToolResult("toolu_2", 0, 1),
            new StatsToolResult("toolu_3", 30, 0),
            new StatsToolResult("toolu_3", 4000, 0),
            new StatsToolResult("u:abc", 800, 0),
            new StatsToolResult("toolu_4", 1, 0),
        ]));
        o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewTool(0, D1, "tool", "Read", false, 2, 100, 1, false), ToolRow(o, "tool", "Read"));
        Assert.Equal(new StatsOverviewTool(0, D1, "file", @"src\a.cs", false, 1, 100, 0, false), ToolRow(o, "file", @"src\a.cs"));
        Assert.Equal(new StatsOverviewTool(0, D1, "file", "bild.png", false, 1, 0, 1, false), ToolRow(o, "file", "bild.png"));
        Assert.Equal(1008, ToolRow(o, "skill", "brainstorming").Est);   // 4030 ÷ 4 = 1007,5 → 1008 (vom Nullpunkt weg)
        Assert.Equal(200, ToolRow(o, "skill", "review", byUser: true).Est);
        Assert.Equal(0, ToolRow(o, "mcp", "claude_ai_Notion/search", agent: true).Est);   // 0,25 → 0
        var expected = o.Tools;

        // dieselben Aufrufe und Ergebnisse noch einmal (Kopie in einer zweiten Sitzung, Lesen von vorn): nichts doppelt
        store.Commit(B(
            uses: [Use("toolu_1", key: "Read", file: @"src\a.cs", session: "s2"), Use("toolu_3", kind: "skill", key: "brainstorming", session: "s2")],
            results: [new StatsToolResult("toolu_1", 400, 0), new StatsToolResult("toolu_3", 4000, 0), new StatsToolResult("toolu_3", 30, 0),
                      new StatsToolResult("u:abc", 800, 0), new StatsToolResult("toolu_2", 0, 1)]));
        o = store.Overview(Recent);
        Assert.Equal(expected, o.Tools);
    }

    [Fact]
    public void Ergebnis_ohne_Aufruf_faellt_weg()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(results: [new StatsToolResult("toolu_x", 4000, 2)]));
        Assert.Empty(store.Overview(Recent).Tools);

        // ein Aufruf mit derselben Kennung im anderen Projekt holt sich das Ergebnis dieses Projekts nicht
        store.Commit(B(P2, uses: [Use("toolu_y", session: "s7")]));
        store.Commit(B(P1, results: [new StatsToolResult("toolu_y", 4000, 0)]));
        Assert.Equal(0, ToolRow(store.Overview(Recent), "tool", "Bash", session: "s7").Est);

        // das verworfene Ergebnis ist nicht gemerkt: kommt der Aufruf später und das Ergebnis erneut, zählt es einmal
        store.Commit(B(uses: [Use("toolu_x")]));   // s1 ist die zweite Sitzung (Stelle 1), s7 kam zuerst
        Assert.Equal(new StatsOverviewTool(1, D1, "tool", "Bash", false, 1, 0, 0, false), ToolRow(store.Overview(Recent), "tool", "Bash"));
        store.Commit(B(results: [new StatsToolResult("toolu_x", 4000, 2)]));
        Assert.Equal(new StatsOverviewTool(1, D1, "tool", "Bash", false, 1, 1000, 2, false), ToolRow(store.Overview(Recent), "tool", "Bash"));
    }

    [Fact]
    public void Agent_Aufruf_nicht_unter_Werkzeugen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(B(
            uses: [Use("toolu_a", kind: "agentcall", key: "Agent")],
            results: [new StatsToolResult("toolu_a", 5000, 0)],
            agentCalls: [("toolu_a", "code-reviewer"), ("toolu_b", "")]));

        Assert.Empty(store.Overview(Recent).Tools);
        Assert.Equal("code-reviewer", store.AgentCallType(P1, "toolu_a"));
        Assert.Equal("code-reviewer", store.AgentCallType(P1.ToLowerInvariant(), "toolu_a"));
        Assert.Equal("", store.AgentCallType(P1, "toolu_b"));   // Aufruf ohne subagent_type
        Assert.Null(store.AgentCallType(P1, "toolu_c"));
        Assert.Null(store.AgentCallType(P2, "toolu_a"));

        // die erste Art gilt; nur ein leerer Wert wird nachgetragen
        store.Commit(B(agentCalls: [("toolu_a", "pruefer"), ("toolu_b", "Explore")]));
        Assert.Equal("code-reviewer", store.AgentCallType(P1, "toolu_a"));
        Assert.Equal("Explore", store.AgentCallType(P1, "toolu_b"));
    }

    [Fact]
    public void Agentendatei_zaehlt_einmal_als_Lauf_mit_ihrer_Art()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var f1 = new StatsAgentFile("agent-a1", "s1", D1, "pruefer");
        store.Commit(B(agentFiles: [f1, f1, new StatsAgentFile("agent-a2", "s1", D1, "pruefer"), new StatsAgentFile("agent-a3", "s1", D1.AddDays(1), "")]));
        // dieselbe Datei als Kopie mit anderer Art und anderem Tag: zählt nicht, die Art bleibt
        store.Commit(B(agentFiles: [new StatsAgentFile("AGENT-A1", "s2", D1.AddDays(2), "Explore")]));
        store.Commit(B(P2, agentFiles: [new StatsAgentFile("agent-a1", "s7", D1, "Explore")]));

        Assert.Equal("pruefer", store.AgentTypeOf(P1, "agent-a1"));
        Assert.Equal("", store.AgentTypeOf(P1, "agent-a3"));
        Assert.Equal("Explore", store.AgentTypeOf(P2, "agent-a1"));
        Assert.Null(store.AgentTypeOf(P1, "agent-zz"));

        var o = store.Overview(Recent);
        Assert.Equal(3, o.Runs.Count);
        Assert.Equal(new StatsOverviewRun(0, D1, "pruefer", 2), Assert.Single(o.Runs, r => SessionOf(o, r.S) == "s1" && r.Day == D1));
        Assert.Equal(1, Assert.Single(o.Runs, r => SessionOf(o, r.S) == "s1" && r.Day == D1.AddDays(1) && r.AgentType == "").Runs);
        Assert.Equal(1, Assert.Single(o.Runs, r => SessionOf(o, r.S) == "s7").Runs);
    }

    // ------------------------------------------------------------------ Übersicht

    [Fact]
    public void Tier_1_ueber_100000_Prompt()
    {
        Assert.Equal(0, StatsAnswerRow.TierOf(U(input: 100_000, output: 999_999)));   // Ausgabe zählt nicht zum Prompt
        Assert.Equal(1, StatsAnswerRow.TierOf(U(input: 100_001)));
        Assert.Equal(1, StatsAnswerRow.TierOf(U(input: 40_000, w5: 30_000, w1h: 10_000, read: 20_001)));
        Assert.Equal(0, StatsAnswerRow.TierOf(U(input: 40_000, w5: 30_000, w1h: 10_000, read: 20_000)));

        using var tmp = new TempDir();
        using var store = Open(tmp);
        const string haiku = "claude-haiku-5-5";
        store.Commit(B(answers:
        [
            A("m1", model: haiku, usage: U(input: 100_000, output: 1)),
            A("m2", model: haiku, usage: U(input: 100_001, output: 2)),
            A("m3", model: haiku, usage: U(input: 50, output: 3)),
        ]));
        var o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewUsage(0, D1, "all", "main", haiku, 0, 2, 100_050, 0, 0, 0, 4), UsageRow(o, "s1", "all", "main", model: haiku));
        Assert.Equal(new StatsOverviewUsage(0, D1, "all", "main", haiku, 1, 1, 100_001, 0, 0, 0, 2), UsageRow(o, "s1", "all", "main", model: haiku, tier: 1));

        Assert.Equal(new StatsCommitResult(0, 1), store.Commit(B(answers: [A("m3", model: haiku, usage: U(input: 50, read: 150_000, output: 3))])));
        o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewUsage(0, D1, "all", "main", haiku, 0, 1, 100_000, 0, 0, 0, 1), UsageRow(o, "s1", "all", "main", model: haiku));
        Assert.Equal(new StatsOverviewUsage(0, D1, "all", "main", haiku, 1, 2, 100_051, 0, 0, 150_000, 5), UsageRow(o, "s1", "all", "main", model: haiku, tier: 1));
        Assert.Equal(2, o.Usage.Count(u => u.Kind == "effort"));

        store.Commit(B(answers: [A("m2", model: haiku, usage: U(input: 10, output: 2)), A("m3", model: haiku, usage: U(input: 50, output: 3))]));
        o = store.Overview(Recent);
        Assert.Equal(3, UsageRow(o, "s1", "all", "main", model: haiku).Answers);
        Assert.DoesNotContain(o.Usage, u => u.Tier == 1);
        Assert.DoesNotContain(o.Usage, u => u.Answers <= 0);
    }

    [Fact]
    public void Overview_alte_Tage_zusammen_mit_day_null()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var old1 = Recent.AddDays(-10);
        var old2 = Recent.AddDays(-1);
        var day0 = Recent;
        var day1 = Recent.AddDays(1);
        store.Commit(B(
            answers:
            [
                A("m1", day: old1, usage: U(input: 100, output: 1)),
                A("m2", day: old2, usage: U(input: 300, output: 2)),
                A("m3", day: day0, usage: U(input: 50, output: 4)),
                A("m4", day: day1, usage: U(input: 70, output: 8)),
                A("a1", day: old1, agent: "pruefer", usage: U(input: 9, output: 9)),
            ],
            uses:
            [
                Use("t1", day: old1), Use("t2", day: old2), Use("t3", day: day0), Use("t4", day: day1),
            ],
            results:
            [
                new StatsToolResult("t1", 1, 0), new StatsToolResult("t2", 1, 0),   // je 0,25, zusammen 0,5 → 1
                new StatsToolResult("t3", 2, 0),                                     // 0,5 → 1
                new StatsToolResult("t4", 5, 0),                                     // 1,25 → 1
            ],
            agentFiles: [new StatsAgentFile("agent-1", "s1", old1, "pruefer"), new StatsAgentFile("agent-2", "s1", old2, "pruefer"),
                         new StatsAgentFile("agent-3", "s1", day0, "pruefer")]));

        var o = store.Overview(Recent);
        Assert.Equal(new StatsOverviewUsage(0, null, "all", "main", Opus, 0, 2, 400, 0, 0, 0, 3), UsageOn(o, "s1", "all", "main", null));
        Assert.Equal(new StatsOverviewUsage(0, day0, "all", "main", Opus, 0, 1, 50, 0, 0, 0, 4), UsageOn(o, "s1", "all", "main", day0));
        Assert.Equal(new StatsOverviewUsage(0, day1, "all", "main", Opus, 0, 1, 70, 0, 0, 0, 8), UsageOn(o, "s1", "all", "main", day1));
        Assert.Equal(3, UsageOn(o, "s1", "effort", "high", null).Answers);
        Assert.Equal(1, UsageOn(o, "s1", "agent", "pruefer", null).Answers);
        Assert.DoesNotContain(o.Usage, u => u.Day is { } d && d < Recent);

        Assert.Equal(3, o.Context.Count);
        Assert.Equal(new StatsOverviewContext(0, null, 2, 400, 300), Assert.Single(o.Context, c => c.Day is null));
        Assert.Equal(new StatsOverviewContext(0, day0, 1, 50, 50), Assert.Single(o.Context, c => c.Day == day0));

        Assert.Equal(3, o.Tools.Count);
        Assert.Equal(new StatsOverviewTool(0, null, "tool", "Bash", false, 2, 1, 0, false), Assert.Single(o.Tools, t => t.Day is null));
        Assert.Equal(1, Assert.Single(o.Tools, t => t.Day == day0).Est);
        Assert.Equal(1, Assert.Single(o.Tools, t => t.Day == day1).Est);

        Assert.Equal(new StatsOverviewRun(0, null, "pruefer", 2), Assert.Single(o.Runs, r => r.Day is null));
        Assert.Equal(new StatsOverviewRun(0, day0, "pruefer", 1), Assert.Single(o.Runs, r => r.Day == day0));

        // die Grundlast behält ihren echten Tag
        Assert.Equal(old1, Assert.Single(o.Sessions).BaselineDay);

        // mit früherer Grenze stehen alle Tage einzeln
        var all = store.Overview(old1);
        Assert.DoesNotContain(all.Usage, u => u.Day is null);
        Assert.Equal(4, all.Context.Count);
    }

    [Fact]
    public void Lesestand_und_Summen_in_einer_Transaktion()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        using var store = StatsStore.Open(path, out _, out _);
        var head = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
        var batch = B(answers: [A("msg_1")], uses: [Use("toolu_1")], agentFiles: [new StatsAgentFile("agent-1", "s1", D1, "x")],
            sessions: [("s1", @"F:\Proj")], files: [(@"claude:s1.jsonl", new CatalogFileState(1000, 77, 990, head))]);

        // Der Lesestand wird zuletzt geschrieben; scheitert er, darf von den Summen nichts bleiben
        Execute(path, "CREATE TRIGGER stop_files BEFORE INSERT ON files BEGIN SELECT RAISE(ABORT, 'nein'); END;");
        Assert.Throws<SqliteException>(() => store.Commit(batch));
        Assert.Null(store.FileState(@"claude:s1.jsonl"));
        var empty = store.Overview(Recent);
        Assert.Empty(empty.Sessions);
        Assert.Empty(empty.Usage);
        Assert.Empty(empty.Context);
        Assert.Empty(empty.Tools);
        Assert.Empty(empty.Runs);
        Assert.Null(store.AgentTypeOf(P1, "agent-1"));

        Execute(path, "DROP TRIGGER stop_files;");
        Assert.Equal(new StatsCommitResult(1, 0), store.Commit(batch));
        var state = store.FileState(@"CLAUDE:S1.JSONL");   // Quelle ohne Rücksicht auf Groß-/Kleinschreibung
        Assert.NotNull(state);
        Assert.Equal((1000L, 77L, 990L), (state.Length, state.MTimeTicks, state.Offset));
        Assert.Equal(head[..64], state.Head);   // Kopf auf 64 Bytes begrenzt
        Assert.Null(store.FileState("claude:anders.jsonl"));
        var o = store.Overview(Recent);
        Assert.Single(o.Sessions);
        Assert.Single(o.Context);
        Assert.Single(o.Tools);
        Assert.Single(o.Runs);
    }

    // ------------------------------------------------------------------ Datei

    [Fact]
    public void Neu_angelegt_und_vorhanden()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        using (var store = StatsStore.Open(path, out var opened, out var reason))
        {
            Assert.Equal(StatsOpened.Created, opened);   // Datei fehlte
            Assert.Null(reason);
            Assert.Equal(Path.GetFullPath(path), store.DatabasePath);
            store.Commit(B(answers: [A("msg_1")]));
        }
        Assert.Equal(2L, Scalar(path, "PRAGMA user_version;"));
        Assert.Equal("wal", Scalar(path, "PRAGMA journal_mode;"));
        using (var store = StatsStore.Open(path, out var opened, out var reason))
        {
            Assert.Equal(StatsOpened.Existing, opened);
            Assert.Null(reason);
            Assert.Single(store.Overview(Recent).Sessions);
        }

        // leere Datei ohne Tabellen (user_version 0): neu angelegt, keine Leiste „nach einem Update“
        var emptyPath = StatsPaths.ForTesting(tmp.Combine("leer"));
        Directory.CreateDirectory(Path.GetDirectoryName(emptyPath)!);
        File.WriteAllBytes(emptyPath, []);
        using (var store = StatsStore.Open(emptyPath, out var opened, out var reason))
        {
            Assert.Equal(StatsOpened.Created, opened);
            Assert.Null(reason);
            Assert.Equal(new StatsCommitResult(1, 0), store.Commit(B(answers: [A("msg_1")])));
        }
        Assert.DoesNotContain(Directory.GetFiles(Path.GetDirectoryName(emptyPath)!), f => Path.GetFileName(f).Contains(".alt-") || Path.GetFileName(f).Contains(".kaputt-"));
    }

    [Fact]
    public void Andere_Schemaversion_Rebuilt()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        var folder = Path.GetDirectoryName(path)!;

        // eine Tabelle, user_version 0
        Directory.CreateDirectory(folder);
        Execute(path, "CREATE TABLE fremd(a INTEGER); INSERT INTO fremd VALUES(1); PRAGMA user_version=0;");
        using (var store = StatsStore.Open(path, out var opened, out var reason))
        {
            Assert.Equal(StatsOpened.Rebuilt, opened);
            Assert.Equal("0", reason);
            Assert.Empty(store.Overview(Recent).Sessions);
            Assert.Equal(new StatsCommitResult(1, 0), store.Commit(B(answers: [A("msg_1")])));
        }
        Assert.Equal(0L, Scalar(path, "SELECT count(*) FROM sqlite_master WHERE name = 'fremd';"));
        Assert.DoesNotContain(Directory.GetFiles(folder), f => Regex.IsMatch(Path.GetFileName(f), @"\.alt-"));   // beiseite, dann gelöscht

        // höhere Version (etwa nach einem Downgrade des Cockpits): ebenso neu, die alten Summen sind fort
        Execute(path, "PRAGMA user_version=3;");
        using (var store = StatsStore.Open(path, out var opened, out var reason))
        {
            Assert.Equal(StatsOpened.Rebuilt, opened);
            Assert.Equal("3", reason);
            Assert.Empty(store.Overview(Recent).Usage);
        }
        Assert.DoesNotContain(Directory.GetFiles(folder), f => Regex.IsMatch(Path.GetFileName(f), @"\.alt-"));
        using (var store = StatsStore.Open(path, out var opened, out _))
            Assert.Equal(StatsOpened.Existing, opened);
        Assert.Equal(2L, Scalar(path, "PRAGMA user_version;"));
    }

    [Fact]
    public void Kaputte_Datei_SetAside()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var garbage = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Das ist keine Datenbank. ", 400)));
        File.WriteAllBytes(path, garbage);

        using (var store = StatsStore.Open(path, out var opened, out var reason))
        {
            Assert.Equal(StatsOpened.SetAside, opened);
            Assert.Equal("SqliteException", reason);   // Typname der Ausnahme, ohne Pfad und ohne Daten
            var aside = Assert.Single(Directory.GetFiles(folder), f => Regex.IsMatch(Path.GetFileName(f), @"^stats\.db\.kaputt-\d{8}-\d{6}$"));
            Assert.Equal(garbage, File.ReadAllBytes(aside));
            Assert.Equal(new StatsCommitResult(1, 0), store.Commit(B(answers: [A("msg_1")])));
        }
        using var again = StatsStore.Open(path, out var second, out var secondReason);
        Assert.Equal(StatsOpened.Existing, second);
        Assert.Null(secondReason);
        Assert.Single(again.Overview(Recent).Sessions);
    }

    [Fact]
    public void Beschaedigte_Seite_SetAside()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        var folder = Path.GetDirectoryName(path)!;
        using (var store = StatsStore.Open(path, out _, out _))
            store.Commit(B(answers: Enumerable.Range(0, 400).Select(i => A($"msg_{i:D4}" + new string('x', 200), session: $"s{i}")).ToList()));
        Assert.False(File.Exists(path + "-wal"));
        var pageSize = Convert.ToInt32(Scalar(path, "PRAGMA page_size;"));
        var bytes = File.ReadAllBytes(path);
        var pages = bytes.Length / pageSize;
        Assert.True(pages >= 20, $"nur {pages} Seiten");
        for (var p = pages / 2; p < pages / 2 + 3; p++)
            Array.Fill(bytes, (byte)0xA5, p * pageSize, pageSize);
        File.WriteAllBytes(path, bytes);

        using var again = StatsStore.Open(path, out var opened, out var reason);
        Assert.Equal(StatsOpened.SetAside, opened);
        Assert.Contains(reason, (string[])["IntegrityException", "SqliteException"]);   // quick_check oder schon das Lesen des Schemas
        Assert.Single(Directory.GetFiles(folder), f => Regex.IsMatch(Path.GetFileName(f), @"^stats\.db\.kaputt-\d{8}-\d{6}$"));
        Assert.Empty(again.Overview(Recent).Sessions);
    }

    [Fact]
    public void Belegt_wirft_SqliteException_nach_2s()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        using var store = StatsStore.Open(path, out _, out _);
        using var other = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        other.Open();
        using (var hold = other.CreateCommand())
        {
            hold.CommandText = "BEGIN IMMEDIATE;";   // ein anderer Schreiber hält die Sperre
            hold.ExecuteNonQuery();
        }

        var watch = Stopwatch.StartNew();
        var e = Assert.Throws<SqliteException>(() => store.Commit(B(answers: [A("msg_1")])));
        watch.Stop();
        Assert.Equal(5, e.SqliteErrorCode);   // SQLITE_BUSY
        Assert.InRange(watch.Elapsed.TotalSeconds, 1.5, 10);   // busy_timeout 2000 ms, nicht 30 s

        // Lesen blockiert nicht (WAL)
        Assert.Empty(store.Overview(Recent).Sessions);

        using (var release = other.CreateCommand())
        {
            release.CommandText = "ROLLBACK;";
            release.ExecuteNonQuery();
        }
        Assert.Equal(new StatsCommitResult(1, 0), store.Commit(B(answers: [A("msg_1")])));
    }
}
