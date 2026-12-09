// StatsStoreHintsTests.cs – Fassung 2 von stats.db: Vorkommen und Stände der Hinweise
// Stand: 2026-12-01
using System.Text.Json;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsStoreHintsTests
{
    private const string P1 = "F--Proj";
    private const string P2 = "F--Andere";
    private const string Opus = "claude-opus-5-5";
    private const string Haiku = "claude-haiku-5-5";
    private static readonly DateOnly D1 = new(2026, 11, 20);
    private static readonly DateOnly Recent = D1.AddDays(-40);
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);

    private static StatsStore Open(TempDir tmp) => StatsStore.Open(StatsPaths.ForTesting(tmp.Combine("stats")), out _, out _);

    private static StatsBatch Batch(string project = P1, IReadOnlyList<HintRow>? hints = null, IReadOnlyList<HintStandRow>? stands = null,
        IReadOnlyList<StatsAnswerRow>? answers = null, IReadOnlyList<StatsToolUseRow>? uses = null,
        IReadOnlyList<(string SessionId, string? Cwd)>? sessions = null) =>
        new(project, [], sessions ?? [], answers ?? [], uses ?? [], [], [], [], hints, stands);

    private static HintRow Hint(string key, string rule = "H2", string subject = "SessionStart", DateOnly? day = null,
        DateTimeOffset? at = null, HintNumbers? numbers = null) =>
        new(key, day ?? D1, rule, subject, at ?? T0, numbers);

    private static HintStandRow Stand(string kind, string session, DateTimeOffset at, string data = "{}") => new(kind, session, at, data);

    private static StatsAnswerRow Answer(string key, string session = "s1", DateOnly? day = null, string model = Opus,
        long input = 10, DateTimeOffset? at = null, bool main = true)
    {
        var u = new StatsUsage(input, 0, 0, 0, 5);
        return new StatsAnswerRow(key, session, day ?? D1, main, !main, main ? "" : "Explore", model, StatsAnswerRow.TierOf(u), "high", u, at);
    }

    private static HintCount Count(HintFacts f, string dir, string rule, string? subject = null) =>
        Assert.Single(f.Counts, c => c.Dir == dir && c.Rule == rule && (subject is null || c.Subject == subject));

    private static object? Scalar(string dbPath, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    [Fact]
    public void Dasselbe_Stueck_zweimal_zaehlt_einmal_je_Projekt()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var hints = new[] { Hint("u1/0") };
        store.Commit(Batch(P1, hints));
        store.Commit(Batch(P1, hints));
        store.Commit(Batch(P2, hints));   // anderes Projekt, gleicher Schlüssel: zählt dort einmal
        var f = store.HintFacts(Recent);
        Assert.Equal(1, Assert.Single(Count(f, P1, "H2").Days).Count);
        Assert.Equal(1, Assert.Single(Count(f, P2, "H2").Days).Count);
    }

    [Fact]
    public void Tage_vor_recentFrom_ohne_Tag_summiert_LastDay_ist_der_letzte_Tag()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var old1 = D1.AddDays(-50);
        var old2 = D1.AddDays(-60);
        store.Commit(Batch(P1,
        [
            Hint("a", day: old1), Hint("b", day: old2), Hint("c", day: D1), Hint("d", day: D1), Hint("e", day: D1.AddDays(-1)),
        ]));
        var c = Count(store.HintFacts(Recent), P1, "H2");
        Assert.Equal(D1, c.LastDay);
        Assert.Contains(new HintDay(null, 2), c.Days);
        Assert.Contains(new HintDay(D1, 2), c.Days);
        Assert.Contains(new HintDay(D1.AddDays(-1), 1), c.Days);
        Assert.Equal(3, c.Days.Count);
        // nur alte Tage: LastDay bleibt der echte letzte Tag
        store.Commit(Batch(P2, [Hint("x", day: old2), Hint("y", day: old1)]));
        var o = Count(store.HintFacts(Recent), P2, "H2");
        Assert.Equal(old1, o.LastDay);
        Assert.Equal([new HintDay(null, 2)], o.Days);
    }

    [Fact]
    public void LastAt_und_Zahlen_der_spaetesten_Zeile_auch_wenn_die_aeltere_spaeter_kommt()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var late = new HintNumbers(5000, 25000, "token");
        var early = new HintNumbers(100, null, "kb");
        store.Commit(Batch(P1, [Hint("late", at: T0.AddHours(2), numbers: late)]));
        store.Commit(Batch(P1, [Hint("early", at: T0, numbers: early)]));
        var c = Count(store.HintFacts(Recent), P1, "H2");
        Assert.Equal(T0.AddHours(2), c.LastAt);
        Assert.Equal(late, c.Numbers);
        Assert.Equal(2, Assert.Single(c.Days).Count);
    }

    [Fact]
    public void Mehrere_Tage_LastAt_Zahlen_und_Schreibweise_der_spaetesten_Zeile_unabhaengig_vom_Schreiben()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var early = Hint("e", "H9", "C:\\x\\datei.md", D1.AddDays(-1), T0.AddDays(-1), new HintNumbers(30_000, 25_000, "token"));
        var late = Hint("l", "H9", "C:\\X\\Datei.md", D1, T0, new HintNumbers(40_000, 25_000, "token"));
        store.Commit(Batch(P1, [late]));
        store.Commit(Batch(P1, [early]));
        var c = Count(store.HintFacts(Recent), P1, "H9");
        Assert.Equal((2, D1, T0), (c.Days.Count, c.LastDay, c.LastAt!.Value));
        Assert.Equal(("C:\\X\\Datei.md", 40_000L), (c.Subject, c.Numbers!.Value));
    }

    [Fact]
    public void Spaeteste_Zeile_ohne_Zahlen_ersetzt_aeltere_Zahlen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch(P1, [Hint("a", at: T0, numbers: new HintNumbers(7, 9, "token"))]));
        store.Commit(Batch(P1, [Hint("b", at: T0.AddMinutes(5), numbers: null)]));
        var c = Count(store.HintFacts(Recent), P1, "H2");
        Assert.Null(c.Numbers);
        Assert.Equal(T0.AddMinutes(5), c.LastAt);
    }

    [Fact]
    public void Gefalteter_Pfad_ist_eine_Zeile_mit_der_Schreibweise_der_juengsten()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch(P1,
        [
            Hint("a", "H3", "c:/proj/claude.md", at: T0),
            Hint("b", "H3", "C:\\Proj\\CLAUDE.md", at: T0.AddHours(1)),
            Hint("c", "H3", "c:\\proj\\Claude.md", at: T0.AddMinutes(30)),
        ]));
        var c = Count(Assert.IsType<HintFacts>(store.HintFacts(Recent)), P1, "H3");
        Assert.Equal("C:\\Proj\\CLAUDE.md", c.Subject);
        Assert.Equal(3, Assert.Single(c.Days).Count);
        // Namen anderer Regeln werden nicht gefaltet
        store.Commit(Batch(P1, [Hint("d", "H2", "SessionStart"), Hint("e", "H2", "sessionstart")]));
        Assert.Equal(2, store.HintFacts(Recent).Counts.Count(x => x.Rule == "H2"));
    }

    [Fact]
    public void Stand_spaetere_Zeit_ersetzt_fruehere_und_gleiche_nicht()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch(P1, stands: [Stand("instructions", "s1", T0, "{\"a\":1}")]));
        store.Commit(Batch(P1, stands: [Stand("instructions", "s2", T0.AddHours(1), "{\"a\":2}")]));
        store.Commit(Batch(P1, stands: [Stand("instructions", "s3", T0.AddMinutes(10), "{\"a\":3}")]));   // früher
        store.Commit(Batch(P1, stands: [Stand("instructions", "s4", T0.AddHours(1), "{\"a\":4}")]));      // gleich
        store.Commit(Batch(P1, stands: [Stand("skills", "s1", T0, "{\"b\":1}")]));
        var s = store.HintFacts(Recent).Stands;
        var i = Assert.Single(s, x => x.Kind == "instructions");
        Assert.Equal("s2", i.SessionId);
        Assert.Equal(T0.AddHours(1), i.At);
        Assert.Equal("{\"a\":2}", i.Data);
        Assert.Equal(P1, i.Dir);
        Assert.Single(s, x => x.Kind == "skills");
    }

    [Fact]
    public void Stand_FirstModel_ContextMax_und_unbekannte_Sitzung()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch(P1,
            answers:
            [
                Answer("m1", "s1", D1, Opus, input: 30_000, at: T0),
                Answer("m2", "s1", D1.AddDays(1), "claude-sonnet-5-5", input: 90_000, at: T0.AddDays(1)),
                Answer("m3", "s1", D1.AddDays(1), "claude-sonnet-5-5", input: 50_000, at: T0.AddDays(1)),
            ],
            stands: [Stand("instructions", "s1", T0), Stand("skills", "ohne-sitzung", T0)]));
        var s = store.HintFacts(Recent).Stands;
        var known = Assert.Single(s, x => x.Kind == "instructions");
        Assert.Equal(Opus, known.FirstModel);   // Modell der Grundlast-Antwort, nicht das spätere
        Assert.Equal(90_000, known.ContextMax);
        var unknown = Assert.Single(s, x => x.Kind == "skills");
        Assert.Null(unknown.FirstModel);
        Assert.Equal(0, unknown.ContextMax);
    }

    [Fact]
    public void Projekte_Cwd_ist_die_der_Sitzung_mit_der_spaetesten_Antwort()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch(P1,
            answers: [Answer("m2", "s2", at: T0.AddHours(1)), Answer("m1", "s1", at: T0)],
            sessions: [("s2", "C:\\neu"), ("s1", "C:\\alt")]));   // die Sitzung der spätesten Antwort hat die kleinere id
        store.Commit(Batch(P2, hints: [Hint("a")]));   // Projekt ohne Sitzung
        var p = store.HintFacts(Recent).Projects;
        Assert.Equal("C:\\neu", Assert.Single(p, x => x.Dir == P1).Cwd);
        Assert.Null(Assert.Single(p, x => x.Dir == P2).Cwd);
    }

    [Fact]
    public void H15_aus_den_Antworten_mit_Praefix_nur_Stufe_1_Modelle_mit_Long_Haupt_und_Agent()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var day2 = D1.AddDays(-2);
        store.Commit(Batch(P1, answers:
        [
            Answer("h1", "s1", D1, Haiku, input: 150_000, at: T0),                        // Haupt
            Answer("h2", "s1", D1, Haiku, input: 160_000, at: T0, main: false),           // Agent
            Answer("h3", "s1", day2, "claude-haiku-5-5-20260101", input: 150_000),        // anderes Datum der Kennung, gleiches Präfix
            Answer("h4", "s1", D1, Haiku, input: 1_000),
            Answer("o1", "s1", D1, Opus, input: 150_000),                                 // Opus ohne Long
            Answer("u1", "s1", D1, "unbekanntes-modell", input: 150_000),
            Answer("old", "s1", D1.AddDays(-80), Haiku, input: 150_000),                  // vor recentFrom
        ]));
        var c = Count(store.HintFacts(Recent), P1, "H15");
        Assert.Equal("claude-haiku-5-5", c.Subject);
        Assert.Equal(D1, c.LastDay);
        Assert.Null(c.LastAt);
        Assert.Null(c.Numbers);
        Assert.Contains(new HintDay(D1, 2), c.Days);
        Assert.Contains(new HintDay(day2, 1), c.Days);
        Assert.Contains(new HintDay(null, 1), c.Days);
        Assert.Equal(3, c.Days.Count);
        Assert.Single(store.HintFacts(Recent).Counts, x => x.Rule == "H15");
    }

    [Fact]
    public void Ein_Stueck_nur_mit_Hinweisen_wird_geschrieben()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        Assert.Equal(new StatsCommitResult(0, 0), store.Commit(Batch(P1, [Hint("a")])));
        Assert.Single(store.HintFacts(Recent).Counts);
        store.Commit(Batch(P2, stands: [Stand("agents", "s9", T0)]));
        Assert.Single(store.HintFacts(Recent).Stands);
        // leere Listen schreiben weiter nichts
        store.Commit(Batch("F--Leer", [], []));
        Assert.DoesNotContain(store.HintFacts(Recent).Projects, p => p.Dir == "F--Leer");
    }

    [Fact]
    public void UseOf_liest_Art_Schluessel_und_Datei_ohne_etwas_anzulegen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch(P1, answers: [Answer("m1")],
            uses: [new StatsToolUseRow("t1", "s1", D1, "tool", "Read", "C:\\x\\a.md", false, false),
                   new StatsToolUseRow("t2", "s1", D1, "mcp", "srv__tool", null, false, false)]));
        Assert.Equal(("tool", "Read", "C:\\x\\a.md"), store.UseOf(P1, "t1"));
        Assert.Equal(("mcp", "srv__tool", null), store.UseOf(P1, "t2"));
        Assert.Null(store.UseOf(P1, "nix"));
        Assert.Null(store.UseOf(P2, "t1"));
        Assert.Null(store.UseOf("", "t1"));
        Assert.DoesNotContain(store.HintFacts(Recent).Projects, p => p.Dir == P2);
    }

    [Fact]
    public void Fassung_1_wird_neu_gebaut_Fassung_2_bleibt()
    {
        using var tmp = new TempDir();
        var path = StatsPaths.ForTesting(tmp.Combine("stats"));
        using (var store = StatsStore.Open(path, out var opened, out _))
        {
            Assert.Equal(StatsOpened.Created, opened);
            store.Commit(Batch(P1, [Hint("a")]));
        }
        Assert.Equal(2L, Scalar(path, "PRAGMA user_version;"));
        using (var store = StatsStore.Open(path, out var opened, out var reason))
        {
            Assert.Equal(StatsOpened.Existing, opened);
            Assert.Null(reason);
            Assert.Single(store.HintFacts(Recent).Counts);
        }
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version=1;";
            cmd.ExecuteNonQuery();
        }
        using (var store = StatsStore.Open(path, out var opened, out var reason))
        {
            Assert.Equal(StatsOpened.Rebuilt, opened);
            Assert.Equal("1", reason);
            var f = store.HintFacts(Recent);
            Assert.Empty(f.Counts);
            Assert.Empty(f.Stands);
            Assert.Empty(f.Projects);
            Assert.Equal(Recent, f.RecentFrom);
        }
    }

    [Fact]
    public void HintStandData_ist_als_JSON_lesbar()
    {
        var stand = new HintStand("skills", [], 0, 3, ["a", "b", "c"], 0);
        var json = JsonSerializer.Serialize(new HintStandData("2.1.0", stand), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var back = JsonSerializer.Deserialize<HintStandData>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("2.1.0", back!.Version);
        Assert.Equal(3, back.Stand.Count);
        Assert.Equal(["a", "b", "c"], back.Stand.Names);
    }
}
