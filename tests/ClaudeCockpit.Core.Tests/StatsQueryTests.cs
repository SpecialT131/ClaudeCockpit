// StatsQueryTests.cs – Abfragen der Statistik für Claude (MCP) auf einer künstlichen stats.db
// Zweck: Je Bereich die erwarteten Zeilen mit von Hand gerechneten Werten (Gewichte × 1e6 als Konstanten, Datensatz StatsTestData),
//        answers gegen usage, ≈ bei „Alle“ mit Tagen vor heute − 40 genau wie StatsStore.Overview, Matrix-Meldungen in Notes,
//        Gleichstand nach Name, Verlauf (Summen = Überblick, Woche ab Montag, unbekanntes Modell), Vergleich (Zeile nur in B, Kürzung
//        nach dem Verbinden), Known/Days/LastAnswerAt, leere Datei und der Projektfilter über 5 000 Sitzungen.
// Stand: 2026-12-09
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;
using D = ClaudeCockpit.Core.Tests.StatsTestData;

namespace ClaudeCockpit.Core.Tests;

/// <summary>Die Datei des Datensatzes einmal je Testklasse.</summary>
public sealed class StatsQueryData : IDisposable
{
    private readonly TempDir _tmp = new();

    public StatsQueryData()
    {
        DbPath = StatsPaths.ForTesting(_tmp.Combine("stats"));
        D.Create(DbPath, StatsQueryTests.Today);
    }

    public string DbPath { get; }

    public void Dispose() => _tmp.Dispose();
}

public sealed class StatsQueryTests(StatsQueryData data) : IClassFixture<StatsQueryData>
{
    public static readonly DateOnly Today = new(2026, 11, 20);   // ein Freitag
    private static readonly DateOnly RecentFrom = Today.AddDays(-CentralStats.RecentDays);

    // Gewichte × 1e6 von Hand (ModelWeights 2026-11-24; Tabelle im Kopf von StatsTestData)
    private const decimal W1 = 21_000, W2 = 9_450, W3 = 9_500, W5 = 8_400, W6 = 2_700, W7 = 1_000, W8 = 3_000, W9 = 9_000, W10 = 600, W12 = 60_000;
    private const decimal WAll = W1 + W2 + W3 + W5 + W6 + W7 + W8 + W9 + W10 + W12;   // 124 650
    private const decimal W7d = W1 + W2 + W3 + W5 + W6 + W12;                        // 111 050

    private static readonly StatsFilter None = new(null, null, null, null, null, StatsWho.All);
    private static readonly StatsRange AllDays = new(Today.AddDays(-60), Today, "alle Daten", true);
    private static readonly StatsRange Days7 = new(Today.AddDays(-6), Today, "letzte 7 Tage", false);

    private sealed record Box<T>(T Value);

    private T Read<T>(Func<SqliteConnection, SqliteTransaction, T> read, string? path = null) where T : class
    {
        var result = StatsReader.Read(path ?? data.DbPath, read, out var problem, out _);
        Assert.Null(problem);
        return result!;
    }

    private StatsSummary Summary(StatsRange r, StatsFilter? f = null, IReadOnlyList<StatsModelInfo>? models = null, string? path = null) =>
        Read((c, t) => StatsQuery.Summary(c, t, r, f ?? None, models ?? D.Catalog, RecentFrom), path);

    private StatsRanking Ranking(StatsArea area, StatsRange? r = null, StatsFilter? f = null, string sort = "share", int limit = 20,
        IReadOnlyList<StatsModelInfo>? models = null, string? path = null) =>
        Read((c, t) => StatsQuery.Ranking(c, t, r ?? AllDays, f ?? None, models ?? D.Catalog, RecentFrom, area, sort, limit), path);

    private StatsSeries Series(StatsRange r, string step, string split, StatsFilter? f = null, string? path = null) =>
        Read((c, t) => StatsQuery.Series(c, t, r, f ?? None, D.Catalog, RecentFrom, step, split), path);

    private static void Near(decimal expected, decimal? actual)
    {
        Assert.NotNull(actual);
        Assert.True(Math.Abs(expected - actual!.Value) <= 1e-20m * Math.Max(1m, Math.Abs(expected)), $"erwartet {expected}, war {actual}");
    }

    private static decimal Pct(decimal part, decimal whole) => part * 100 / whole;

    private static decimal Base(long baseline, long requests, long sum) => Math.Min(100m, (decimal)baseline * requests * 100 / sum);

    // ------------------------------------------------------------------ Überblick

    [Fact]
    public void Ueberblick_alle_Tage()
    {
        var s = Summary(AllDays);

        Assert.Equal(12, s.Answers);
        Assert.Equal(3, s.AgentAnswers);
        Assert.Equal(new StatsTokens(25_600, 8_000, 306_000, 6_400), s.Tokens);   // nur Antworten mit bekanntem Gewicht
        Near(Pct(WAll - W2 - W7, WAll), s.MainShare);
        Near(Pct(W2 + W7, WAll), s.AgentShare);
        Near(Pct(306_000, 339_600), s.Cache);
        Near((Base(122_000, 2, 135_000) * 2 + Base(3000, 2, 6100) * 2 + Base(34_000, 2, 184_000) * 2 + Base(2000, 2, 3000) * 2 +
              Base(4000, 1, 4000)) / 9, s.BaselineShare);
        Assert.Equal(33_000, s.BaselineAvg);
        Assert.Equal(122_000, s.BaselineMax);
        Assert.Equal(150_000, s.ContextMax);
        Near(50m, s.ContextPercent);   // Haiku und Sonnet je eine Hauptantwort → Haiku (Kennung), Fenster 300 000
        Assert.Equal(new[] { (D.Unknown, 2L) }, s.Unknown);
        Assert.Empty(s.Notes);
    }

    [Fact]
    public void Ueberblick_7_Tage_mit_Grundlast_einer_Sitzung_ohne_Kontext_im_Zeitraum()
    {
        var s = Summary(Days7);

        Assert.Equal(8, s.Answers);
        Assert.Equal(2, s.AgentAnswers);
        Assert.Equal(new StatsTokens(13_600, 8_000, 306_000, 4_800), s.Tokens);
        Near(Pct(W7d - W2, W7d), s.MainShare);
        Near(Pct(W2, W7d), s.AgentShare);
        Near(Pct(306_000, 327_600), s.Cache);
        Near((Base(122_000, 2, 135_000) * 2 + Base(3000, 2, 6100) * 2 + Base(34_000, 2, 184_000) * 2) / 6, s.BaselineShare);
        Assert.Equal(40_750, s.BaselineAvg);
        Assert.Equal(122_000, s.BaselineMax);
        Assert.Equal(150_000, s.ContextMax);
        Assert.Equal(new[] { (D.Unknown, 2L) }, s.Unknown);
    }

    [Fact]
    public void Ueberblick_ohne_Fenster_nennt_nur_Token_und_Projekt_mit_eigenem_Hauptmodell()
    {
        Assert.Null(Summary(AllDays, models: []).ContextPercent);

        var alpha = Summary(AllDays, None with { Folder = StatsFilter.FolderKey(D.CwdAlphaOther) });
        Assert.Equal(5, alpha.Answers);
        Assert.Equal(new StatsTokens(3_600, 4_000, 136_000, 1_800), alpha.Tokens);
        Near((Base(122_000, 2, 135_000) * 2 + Base(3000, 2, 6100) * 2) / 4, alpha.BaselineShare);
        Assert.Equal(62_500, alpha.BaselineAvg);
        Assert.Equal(122_000, alpha.ContextMax);
        Near(Pct(122_000, 300_000), alpha.ContextPercent);   // Haiku und Sonnet gleich oft → Haiku
    }

    // ------------------------------------------------------------------ Genaue Ranglisten

    [Fact]
    public void Projekte_nach_Ordner_mit_Ordner_unbekannt()
    {
        var p = Ranking(StatsArea.Projects);

        Assert.Equal([@"c:\proj\beta", @"c:\proj\alpha", ""], p.Rows.Select(r => r.Key));
        Assert.Equal(["Beta", "alpha", "Ordner unbekannt"], p.Rows.Select(r => r.Name));
        Assert.Equal([D.CwdBeta, D.CwdAlpha, null], p.Rows.Select(r => r.Extra));
        Near(Pct(W6 + W7 + W8 + W9 + W12, WAll), p.Rows[0].Share);
        Near(Pct(W1 + W2 + W3 + W5, WAll), p.Rows[1].Share);
        Near(Pct(W10, WAll), p.Rows[2].Share);
        Assert.Equal([5L, 5L, 2L], p.Rows.Select(r => r.Answers));
        Assert.Equal(new StatsTokens(18_000, 4_000, 170_000, 4_200), p.Rows[0].Tokens);
        Assert.Equal(new StatsTokens(6_600, 4_000, 136_000, 2_500), p.Rows[1].Tokens);   // samt der Antwort mit Gewicht unbekannt
        Assert.Equal(new StatsTokens(4_100, 0, 0, 450), p.Rows[2].Tokens);
        Near(Pct(170_000, 192_000), p.Rows[0].Cache);
        Near(0m, p.Rows[2].Cache);
        Assert.Equal(0, p.More);
        Assert.Null(p.Rest);
        Assert.Empty(p.Notes);
    }

    [Fact]
    public void Gekuerzte_Liste_mit_Rest_als_Summe()
    {
        var p = Ranking(StatsArea.Projects, limit: 1);

        Assert.Single(p.Rows);
        Assert.Equal(2, p.More);
        var rest = Assert.IsType<StatsRankRow>(p.Rest);
        Assert.Equal("", rest.Key);
        Assert.Equal("weitere 2", rest.Name);
        Near(Pct(W1 + W2 + W3 + W5, WAll) + Pct(W10, WAll), rest.Share);
        Assert.Equal(7, rest.Answers);
        Assert.Equal(new StatsTokens(10_700, 4_000, 136_000, 2_950), rest.Tokens);
    }

    [Fact]
    public void Sitzungen_Modelle_Efforts()
    {
        var s = Ranking(StatsArea.Sessions);
        Assert.Equal([D.S3, D.S1, D.S4, D.S2, D.S5], s.Rows.Select(r => r.Key));
        Assert.Equal("Sitzung b3333333", s.Rows[0].Name);
        Assert.Equal([D.CwdBeta, D.CwdAlpha, D.CwdBeta, D.CwdAlphaOther, null], s.Rows.Select(r => r.Extra));
        Near(Pct(W6 + W7 + W12, WAll), s.Rows[0].Share);
        Near(Pct(W5, WAll), s.Rows[3].Share);

        var m = Ranking(StatsArea.Models);
        Assert.Equal([D.Sonnet, D.Haiku, D.Unknown], m.Rows.Select(r => r.Key));
        Assert.Equal(["Sonnet 4.5", "Haiku 5.5", D.Unknown], m.Rows.Select(r => r.Name));
        Near(Pct(W1 + W2 + W5 + W8 + W9 + W12, WAll), m.Rows[0].Share);
        Near(Pct(W3 + W6 + W7 + W10, WAll), m.Rows[1].Share);
        Assert.Null(m.Rows[2].Share);
        Assert.Equal([6L, 4L, 2L], m.Rows.Select(r => r.Answers));
        Assert.Equal(new StatsTokens(3_100, 0, 0, 750), m.Rows[2].Tokens);

        var e = Ranking(StatsArea.Efforts);
        Assert.Equal(["high", "", "low", "medium"], e.Rows.Select(r => r.Key));
        Assert.Equal(["high", "ohne Angabe", "low", "medium"], e.Rows.Select(r => r.Name));
        Near(Pct(W1 + W2 + W8 + W9 + W12, WAll), e.Rows[0].Share);
        Near(Pct(W3 + W10, WAll), e.Rows[1].Share);
        Near(Pct(W5, WAll), e.Rows[2].Share);
        Near(Pct(W6 + W7, WAll), e.Rows[3].Share);
        Assert.Equal([5L, 3L, 2L, 2L], e.Rows.Select(r => r.Answers));
    }

    [Fact]
    public void Modell_und_Effort_in_der_Folge_des_Katalogs_ohne_Angabe_zuletzt()
    {
        var p = Ranking(StatsArea.ModelEffort);
        Assert.Equal([D.Sonnet + "\0low", D.Sonnet + "\0high", D.Haiku + "\0medium", D.Haiku + "\0", D.Unknown + "\0low", D.Unknown + "\0"],
            p.Rows.Select(r => r.Key));
        Assert.Equal(["Sonnet 4.5", "Sonnet 4.5", "Haiku 5.5", "Haiku 5.5", D.Unknown, D.Unknown], p.Rows.Select(r => r.Name));
        Assert.Equal(["low", "high", "medium", "ohne Angabe", "low", "ohne Angabe"], p.Rows.Select(r => r.Extra));
        Near(Pct(W5, WAll), p.Rows[0].Share);
        Near(Pct(W1 + W2 + W8 + W9 + W12, WAll), p.Rows[1].Share);
        Near(Pct(W6 + W7, WAll), p.Rows[2].Share);
        Near(Pct(W3 + W10, WAll), p.Rows[3].Share);
        Assert.Null(p.Rows[4].Share);

        // Ohne Efforts im Stand: Folge nach Zeichen, '' zuletzt
        var plain = Ranking(StatsArea.ModelEffort, models: [new(D.Sonnet, "Sonnet 4.5", 200_000), new(D.Haiku, "Haiku 5.5", 300_000)]);
        Assert.Equal([D.Sonnet + "\0high", D.Sonnet + "\0low", D.Haiku + "\0medium", D.Haiku + "\0", D.Unknown + "\0low", D.Unknown + "\0"],
            plain.Rows.Select(r => r.Key));
    }

    [Fact]
    public void Agenten_mit_Laeufen_auch_ohne_Antworten()
    {
        var a = Ranking(StatsArea.Agents);
        Assert.Equal(["code-reviewer", "", "test-runner"], a.Rows.Select(r => r.Key));
        Assert.Equal(["code-reviewer", "Agent ohne Art", "test-runner"], a.Rows.Select(r => r.Name));
        Near(Pct(W2, WAll), a.Rows[0].Share);
        Near(Pct(W7, WAll), a.Rows[1].Share);
        Near(0m, a.Rows[2].Share);
        Assert.Equal([2L, 1L, 0L], a.Rows.Select(r => r.Answers));
        Assert.Equal([1L, 1L, 1L], a.Rows.Select(r => r.Runs));

        var week = Ranking(StatsArea.Agents, Days7);
        var row = Assert.Single(week.Rows);
        Assert.Equal("code-reviewer", row.Key);
        Near(Pct(W2, W7d), row.Share);
        Assert.Equal(1, row.Runs);
    }

    // ------------------------------------------------------------------ Geschätzte Ranglisten (≈)

    [Fact]
    public void Werkzeuge_MCP_Skills_Dateien()
    {
        var tools = Ranking(StatsArea.Tools);
        Assert.Equal(["Bash", "Read", "Edit", "Write", "Glob"], tools.Rows.Select(r => r.Key));
        Assert.Equal([1002L, 600L, 100L, 100L, null], tools.Rows.Select(r => r.Est));   // Bash: 1001 + (2 + 2 Zeichen vor heute − 40 → 1)
        Assert.Equal([3L, 3L, 1L, 1L, 1L], tools.Rows.Select(r => r.Calls));
        Assert.Equal(1, tools.Rows[4].Images);
        Near(Pct(1002, 1802), tools.Rows[0].Share);
        Assert.All(tools.Rows, r => Assert.Null(r.Tokens));

        Assert.Equal([1001L, 600L, 100L, 100L, null], Ranking(StatsArea.Tools, Days7).Rows.Select(r => r.Est));

        var mcp = Ranking(StatsArea.Mcp);
        Assert.Equal(["github", "slack"], mcp.Rows.Select(r => r.Key));
        Assert.Equal([750L, 25L], mcp.Rows.Select(r => r.Est));
        Assert.Equal([2L, 1L], mcp.Rows.Select(r => r.Calls));
        Assert.Equal(["2", "1"], mcp.Rows.Select(r => r.Extra));
        Near(Pct(750, 775), mcp.Rows[0].Share);

        var skills = Ranking(StatsArea.Skills);
        Assert.Equal(["superpowers:brainstorming", "review"], skills.Rows.Select(r => r.Key));
        Assert.Equal(["/superpowers:brainstorming", "review"], skills.Rows.Select(r => r.Name));
        Assert.Equal([5000L, 1000L], skills.Rows.Select(r => r.Est));
        Assert.Equal(["1", null], skills.Rows.Select(r => r.Extra));

        // Gleichstand bei ≈ 300: gleicher Name „a.cs“, dann nach Schlüssel (Projekt alpha vor beta)
        var files = Ranking(StatsArea.Files);
        Assert.Equal([@"c:\proj\alpha" + "\0" + D.FilePath, @"c:\proj\beta" + "\0" + D.FilePath], files.Rows.Select(r => r.Key));
        Assert.Equal(["a.cs", "a.cs"], files.Rows.Select(r => r.Name));
        Assert.Equal([300L, 300L], files.Rows.Select(r => r.Est));
        Assert.Equal([2L, 1L], files.Rows.Select(r => r.Calls));
        Assert.Equal([D.FilePath, D.FilePath], files.Rows.Select(r => r.Extra));
    }

    [Fact]
    public void Schaetzung_bei_Alle_wie_die_Uebersicht_mit_Tagen_vor_heute_minus_40()
    {
        using var tmp = new TempDir();
        var path = StatsPaths.ForTesting(tmp.Combine("stats"));
        D.Create(path, Today);
        Dictionary<string, long> fromOverview;
        using (var store = StatsStore.Open(path, out _, out _))
        {
            fromOverview = store.Overview(RecentFrom).Tools.GroupBy(x => x.Kind).ToDictionary(g => g.Key, g => g.Sum(x => x.Est));
        }
        long Sum(StatsArea area) => Ranking(area, limit: StatsQuery.MaxLimit, path: path).Rows.Sum(r => r.Est ?? 0);

        Assert.Equal(1802, fromOverview["tool"]);   // je Tag gerundet wären es 1803
        Assert.Equal(fromOverview["tool"], Sum(StatsArea.Tools));
        Assert.Equal(fromOverview["mcp"], Sum(StatsArea.Mcp));
        Assert.Equal(fromOverview["skill"], Sum(StatsArea.Skills));
        Assert.Equal(fromOverview["file"], Sum(StatsArea.Files));
    }

    [Fact]
    public void Antworten_ergeben_dieselben_Summen_wie_usage()
    {
        const string fromAnswers = """
            SELECT session, day, count(*), sum(input), sum(w5), sum(w1h), sum(read), sum(out) FROM answers GROUP BY session, day ORDER BY session, day;
            """;
        const string fromUsage = """
            SELECT session, day, sum(answers), sum(input), sum(w5), sum(w1h), sum(read), sum(out) FROM usage WHERE kind = 'all'
            GROUP BY session, day ORDER BY session, day;
            """;
        const string effortAnswers = "SELECT session, day, effort, count(*), sum(input + w5 + w1h + read + out) FROM answers GROUP BY session, day, effort ORDER BY 1, 2, 3;";
        const string effortUsage = "SELECT session, day, key, sum(answers), sum(input + w5 + w1h + read + out) FROM usage WHERE kind = 'effort' GROUP BY 1, 2, 3 ORDER BY 1, 2, 3;";
        const string agentAnswers = "SELECT session, day, agent_type, count(*), sum(input + w5 + w1h + read + out) FROM answers WHERE in_agent = 1 GROUP BY 1, 2, 3 ORDER BY 1, 2, 3;";
        const string agentUsage = "SELECT session, day, key, sum(answers), sum(input + w5 + w1h + read + out) FROM usage WHERE kind = 'agent' GROUP BY 1, 2, 3 ORDER BY 1, 2, 3;";

        foreach (var (a, u) in new[] { (fromAnswers, fromUsage), (effortAnswers, effortUsage), (agentAnswers, agentUsage) })
        {
            var left = Read((c, t) => Rows(c, t, a));
            var right = Read((c, t) => Rows(c, t, u));
            Assert.NotEmpty(left);
            Assert.Equal(left, right);
        }
    }

    private static List<string> Rows(SqliteConnection c, SqliteTransaction t, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = t;
        cmd.CommandText = sql;
        using var rd = cmd.ExecuteReader();
        var list = new List<string>();
        while (rd.Read())
        {
            var cells = new object[rd.FieldCount];
            rd.GetValues(cells);
            list.Add(string.Join("|", cells.Select(x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture))));
        }
        return list;
    }

    // ------------------------------------------------------------------ Filter und Matrix

    [Fact]
    public void Matrix_Meldungen_kommen_als_Hinweis_durch()
    {
        var tools = Ranking(StatsArea.Tools, f: None with { Model = D.Sonnet });
        Assert.Empty(tools.Rows);
        Assert.Null(tools.Rest);
        Assert.Equal([StatsTexts.NoToolFilter(["Modell"])], tools.Notes);
        Assert.Equal([StatsTexts.NoToolFilter(["Effort", "Agententyp"])],
            Ranking(StatsArea.Files, f: None with { Effort = "high", AgentType = "x" }).Notes);

        var high = Summary(AllDays, None with { Effort = "HIGH" });   // ohne Groß/klein
        Assert.Equal(5, high.Answers);
        Assert.Null(high.BaselineShare);
        Assert.Null(high.ContextMax);
        Assert.Equal([StatsTexts.ContextMissing(["Effort"])], high.Notes);

        var agents = Summary(AllDays, None with { Who = StatsWho.Agents });
        Assert.Equal(3, agents.Answers);
        Assert.Equal([StatsTexts.ContextMissing(["who = agents"])], agents.Notes);

        var main = Summary(AllDays, None with { Who = StatsWho.Main });
        Assert.Equal(9, main.Answers);
        Assert.Empty(main.Notes);
        Assert.Equal(150_000, main.ContextMax);

        var runs = Ranking(StatsArea.Agents, f: None with { Model = D.Sonnet });
        var row = Assert.Single(runs.Rows);   // nur die Antwort von code-reviewer mit Sonnet; Arten nur mit Läufen fehlen
        Assert.Equal("code-reviewer", row.Key);
        Assert.Null(row.Runs);
        Assert.Equal([StatsTexts.RunsColumnMissing(["Modell"])], runs.Notes);
    }

    [Fact]
    public void Filter_Sitzung_Agententyp_und_who_bei_Werkzeugen()
    {
        Assert.Equal(2, Summary(AllDays, None with { SessionId = D.S2 }).Answers);
        var typed = Summary(AllDays, None with { AgentType = "CODE-reviewer" });
        Assert.Equal(2, typed.Answers);
        Assert.Equal([StatsTexts.ContextMissing(["Agententyp"])], typed.Notes);

        var mcp = Ranking(StatsArea.Mcp, f: None with { Who = StatsWho.Agents });
        var server = Assert.Single(mcp.Rows);
        Assert.Equal(("github", 500L, 1L, "1"), (server.Key, server.Est!.Value, server.Calls!.Value, server.Extra));
        Assert.Empty(Ranking(StatsArea.Tools, f: None with { Who = StatsWho.Agents }).Rows);
        Assert.Equal(["Bash", "Read", "Glob"], Ranking(StatsArea.Tools, f: None with { Folder = @"c:\proj\alpha" }).Rows.Select(r => r.Key));
    }

    [Fact]
    public void Sortierung_nach_Wahl_und_Hinweis_wenn_sie_nicht_passt()
    {
        Assert.Equal([D.S1, D.S2, D.S3, D.S4, D.S5], Ranking(StatsArea.Sessions, sort: "name").Rows.Select(r => r.Key));
        Assert.Equal(["Bash", "Edit", "Glob", "Read", "Write"], Ranking(StatsArea.Tools, sort: "name").Rows.Select(r => r.Key));
        Assert.Equal(["Read", "Bash", "Edit", "Write", "Glob"], Ranking(StatsArea.Tools, Days7, sort: "calls").Rows.Select(r => r.Key));
        Assert.Equal([D.S1, D.S3, D.S2, D.S5], Ranking(StatsArea.Sessions, Days7, sort: "answers").Rows.Select(r => r.Key));
        // nach Token: high 173 400, '' 127 550, medium 42 000, low 6 900 – nach Anteil wäre low vor medium
        Assert.Equal(["high", "", "medium", "low"], Ranking(StatsArea.Efforts, sort: "tokens").Rows.Select(r => r.Key));
        Assert.Equal([D.Unknown, D.Haiku, D.Sonnet], Ranking(StatsArea.Models, sort: "name").Rows.Select(r => r.Key));   // „claude-…“ < „haiku …“

        Assert.Equal([StatsTexts.SortNotApplicable("answers")], Ranking(StatsArea.Tools, sort: "answers").Notes);
        Assert.Equal([StatsTexts.SortNotApplicable("calls")], Ranking(StatsArea.Models, sort: "calls").Notes);
        Assert.Throws<ArgumentOutOfRangeException>(() => Ranking(StatsArea.Tools, sort: "teuer"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Ranking(StatsArea.Tools, limit: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Ranking(StatsArea.Tools, limit: 101));
        Assert.Throws<ArgumentOutOfRangeException>(() => Ranking(StatsArea.Context));
    }

    [Fact]
    public void Gleichstand_nach_Name_wie_die_Seite()
    {
        using var tmp = new TempDir();
        var path = StatsPaths.ForTesting(tmp.Combine("stats"));
        var usage = new StatsUsage(1000, 0, 0, 0, 100);
        var at = new DateTimeOffset(Today.ToDateTime(new TimeOnly(8, 0)), TimeSpan.Zero);
        var answers = new[] { "Zeta", "arm", "Ärger", "B", "b" }
            .Select((type, i) => new StatsAnswerRow($"g{i}", D.S1, Today, false, true, type, D.Sonnet, 0, null, usage, at)).ToList();
        using (var store = StatsStore.Open(path, out _, out _))
            store.Commit(new StatsBatch(D.ProjectAlpha, [], [(D.S1, D.CwdAlpha)], answers, [], [], [], []));

        string[] expected = ["Ärger", "arm", "B", "b", "Zeta"];
        Assert.Equal(expected, Ranking(StatsArea.Agents, path: path).Rows.Select(r => r.Key));
        Assert.Equal(expected, Ranking(StatsArea.Agents, sort: "answers", path: path).Rows.Select(r => r.Key));
        Assert.Equal(expected, Ranking(StatsArea.Agents, sort: "name", path: path).Rows.Select(r => r.Key));
    }

    [Fact]
    public void Gleiche_Kennung_ohne_Gross_und_klein_gilt_als_eine_Sitzung()
    {
        using var tmp = new TempDir();
        var path = StatsPaths.ForTesting(tmp.Combine("stats"));
        var usage = new StatsUsage(1000, 0, 0, 0, 100);
        StatsAnswerRow A(string key, string sid) => new(key, sid, Today, true, false, "", D.Sonnet, 0, null, usage, null);
        using (var store = StatsStore.Open(path, out _, out _))
        {
            store.Commit(new StatsBatch(D.ProjectAlpha, [], [("ABCDEF12-x", D.CwdAlpha)], [A("k1", "ABCDEF12-x")], [], [], [], []));
            store.Commit(new StatsBatch(D.ProjectBeta, [], [("abcdef12-x", D.CwdBeta)], [A("k2", "abcdef12-x")], [], [], [], []));
        }
        var row = Assert.Single(Ranking(StatsArea.Sessions, path: path).Rows);
        Assert.Equal(("ABCDEF12-x", 2L, D.CwdAlpha), (row.Key, row.Answers, row.Extra));
        Assert.Single(Ranking(StatsArea.Projects, path: path).Rows);
    }

    // ------------------------------------------------------------------ Verlauf

    [Fact]
    public void Verlauf_7_Tage_je_Tag_nach_Modell_mit_unbekanntem()
    {
        var s = Series(Days7, "day", "model");
        var expected = new (DateOnly Start, string Group, long Answers, long Tokens, decimal? Weight)[]
        {
            (Today.AddDays(-3), D.Sonnet, 1, 3_200, W5),
            (Today.AddDays(-3), "unbekannt", 1, 3_700, null),
            (Today.AddDays(-1), D.Haiku, 1, 123_000, W3),
            (Today, D.Sonnet, 3, 170_200, W1 + W2 + W12),
            (Today, D.Haiku, 1, 36_000, W6),
            (Today, "unbekannt", 1, 150, null),
        };
        Assert.Equal(expected.Select(e => (e.Start, e.Group, e.Answers, e.Tokens)), s.Rows.Select(r => (r.Start, r.Group, r.Answers, r.Tokens)));
        for (var i = 0; i < expected.Length; i++)
        {
            if (expected[i].Weight is { } w) Near(Pct(w, W7d), s.Rows[i].Share);
            else Assert.Null(s.Rows[i].Share);
        }

        var summary = Summary(Days7);
        Assert.Equal(summary.Answers, s.Rows.Sum(r => r.Answers));
        Assert.Equal(summary.Tokens.Total, s.Rows.Where(r => r.Share is not null).Sum(r => r.Tokens));   // Token des Überblicks: nur bekannte
        Near(100m, s.Rows.Sum(r => r.Share ?? 0));
        Assert.Empty(s.Notes);
    }

    [Fact]
    public void Verlauf_Woche_beginnt_Montag_und_Monat_am_Ersten()
    {
        var weeks = Series(AllDays, "week", "none");
        Assert.All(weeks.Rows, r => Assert.Equal(DayOfWeek.Monday, r.Start.DayOfWeek));
        Assert.Equal(
            [
                (new DateOnly(2026, 9, 21), "alle", 1L, 4_400L), (new DateOnly(2026, 10, 5), "alle", 1L, 2_200L),
                (new DateOnly(2026, 10, 12), "alle", 1L, 1_000L), (new DateOnly(2026, 11, 9), "alle", 1L, 6_000L),
                (new DateOnly(2026, 11, 16), "alle", 6L, 332_400L), (new DateOnly(2026, 11, 16), "unbekannt", 2L, 3_850L),
            ],
            weeks.Rows.Select(r => (r.Start, r.Group, r.Answers, r.Tokens)));
        var all = Summary(AllDays);
        Assert.Equal(all.Answers, weeks.Rows.Sum(r => r.Answers));
        Assert.Equal(all.Tokens.Total, weeks.Rows.Where(r => r.Share is not null).Sum(r => r.Tokens));
        Near(100m, weeks.Rows.Sum(r => r.Share ?? 0));

        var months = Series(AllDays, "month", "none");
        Assert.Equal(
            [
                (new DateOnly(2026, 9, 1), "alle", 1L), (new DateOnly(2026, 10, 1), "alle", 2L), (new DateOnly(2026, 11, 1), "alle", 7L),
                (new DateOnly(2026, 11, 1), "unbekannt", 2L),
            ],
            months.Rows.Select(r => (r.Start, r.Group, r.Answers)));
        Near(Pct(W8 + W9, WAll), months.Rows[1].Share);
    }

    [Fact]
    public void Verlauf_nach_Projekt_und_zu_lang()
    {
        var s = Series(Days7, "day", "project");
        Assert.Equal(
            [
                (Today.AddDays(-3), D.CwdAlpha, 1L), (Today.AddDays(-3), "unbekannt", 1L), (Today.AddDays(-1), D.CwdAlpha, 1L),
                (Today, D.CwdBeta, 2L), (Today, D.CwdAlpha, 2L), (Today, "unbekannt", 1L),
            ],
            s.Rows.Select(r => (r.Start, r.Group, r.Answers)));
        Near(Pct(W6 + W12, W7d), s.Rows[3].Share);

        using var tmp = new TempDir();
        var path = StatsPaths.ForTesting(tmp.Combine("stats"));
        D.Many(path, Today, sessions: 450, answersPerSession: 1, projects: 1, days: 450);
        var all = new StatsRange(Today.AddDays(-449), Today, "alle Daten", true);
        var tooLong = Series(all, "day", "none", path: path);
        Assert.Empty(tooLong.Rows);
        Assert.Equal([StatsTexts.SeriesTooLong("day")], tooLong.Notes);
        Assert.NotEmpty(Series(all, "week", "none", path: path).Rows);
        Assert.Throws<ArgumentOutOfRangeException>(() => Series(all, "hour", "none", path: path));
        Assert.Throws<ArgumentOutOfRangeException>(() => Series(all, "day", "farbe", path: path));
    }

    // ------------------------------------------------------------------ Vergleich

    [Fact]
    public void Vergleich_verbindet_ungekuerzt_und_kuerzt_danach()
    {
        var b = new StatsRange(Today.AddDays(-45), Today.AddDays(-35), "B", false);
        StatsComparison Cmp(int limit) => Read((c, t) => StatsQuery.Compare(c, t, Days7, None, D.Catalog, RecentFrom, b, StatsArea.Sessions, "share", limit));

        var full = Cmp(10);
        Assert.Equal([D.S3, D.S1, D.S2, D.S5, D.S4], full.Rows.Select(r => r.Key));
        Assert.Equal(0, full.More);
        var s4 = full.Rows[4];
        Assert.Equal((0L, 0m), (s4.A!.Answers, s4.A.Share!.Value));   // nur in B: A = 0
        Assert.Equal(2, s4.B!.Answers);
        Near(100m, s4.B.Share);
        Assert.Equal((0L, 0m), (full.Rows[0].B!.Answers, full.Rows[0].B!.Share!.Value));
        Assert.Null(full.Rows[3].B!.Share);

        var cut = Cmp(2);
        Assert.Equal([D.S3, D.S1, ""], cut.Rows.Select(r => r.Key));
        Assert.Equal(3, cut.More);
        var rest = cut.Rows[2];
        Assert.Equal("weitere 3", rest.Name);
        Assert.Equal(3, rest.A!.Answers);
        Near(Pct(W5, W7d), rest.A.Share);
        Assert.Equal(2, rest.B!.Answers);       // die Spitze von B steckt im Rest
        Near(100m, rest.B.Share);

        var total = Read((c, t) => StatsQuery.Compare(c, t, Days7, None, D.Catalog, RecentFrom, b, null, "share", 20));
        var only = Assert.Single(total.Rows);
        Assert.Equal((8L, 2L), (only.A!.Answers, only.B!.Answers));
    }

    // ------------------------------------------------------------------ Known, Tage, Zeit

    [Fact]
    public void Bekannt_Tage_und_juengste_Antwort()
    {
        var known = Read(StatsQuery.Known);
        Assert.Equal(new[] { (D.CwdAlpha, "alpha"), (D.CwdBeta, "Beta") }, known.Projects);
        Assert.Equal([D.S1, D.S2, D.S3, D.S4, D.S5], known.SessionIds);
        Assert.Equal(new[] { (D.Haiku, "Haiku 5.5"), (D.Sonnet, "Sonnet 4.5"), (D.Unknown, D.Unknown) }, known.Models);

        var filter = StatsFilter.Resolve(new StatsFilterInput("ALPHA", null, "Sonnet 4.5", null, null, null), known, null, out var error);
        Assert.Null(error);
        Assert.Equal(3, Summary(AllDays, filter).Answers);

        var days = Read((c, t) => new Box<(DateOnly?, DateOnly?)>(StatsQuery.Days(c, t))).Value;
        Assert.Equal((Today.AddDays(-60), Today), days);
        var last = Read((c, t) => new Box<DateTimeOffset?>(StatsQuery.LastAnswerAt(c, t))).Value;
        Assert.Equal(new DateTimeOffset(Today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero), last);
    }

    [Fact]
    public void Leere_Statistik()
    {
        using var tmp = new TempDir();
        var path = StatsPaths.ForTesting(tmp.Combine("stats"));
        using (StatsStore.Open(path, out _, out _)) { }

        Assert.Equal((null, null), Read((c, t) => new Box<(DateOnly?, DateOnly?)>(StatsQuery.Days(c, t)), path).Value);
        Assert.Null(Read((c, t) => new Box<DateTimeOffset?>(StatsQuery.LastAnswerAt(c, t)), path).Value);
        var s = Summary(AllDays, path: path);
        Assert.Equal((0L, StatsTokens.Zero), (s.Answers, s.Tokens));
        Assert.Null(s.MainShare);
        Assert.Null(s.Cache);
        Assert.Null(s.BaselineShare);
        Assert.Empty(s.Unknown);
        Assert.Empty(Ranking(StatsArea.Projects, path: path).Rows);
        Assert.Empty(Series(AllDays, "day", "model", path: path).Rows);
        var known = Read(StatsQuery.Known, path);
        Assert.Empty(known.Projects);
        Assert.Empty(known.Models);
    }

    [Fact]
    public void Projektfilter_ueber_5000_Sitzungen_im_Speicher()
    {
        using var tmp = new TempDir();
        var path = StatsPaths.ForTesting(tmp.Combine("stats"));
        D.Many(path, Today, sessions: 5000, answersPerSession: 1, projects: 2);
        var p0 = None with { Folder = StatsFilter.FolderKey(@"C:\viel\p0") };

        Assert.Equal(2500, Summary(AllDays, p0, path: path).Answers);
        var sessions = Ranking(StatsArea.Sessions, f: p0, limit: 100, path: path);
        Assert.Equal(100, sessions.Rows.Count);
        Assert.Equal(2400, sessions.More);
        Assert.Equal(2400, sessions.Rest!.Answers);
        Assert.All(sessions.Rows, r => Assert.Equal(@"C:\viel\p0", r.Extra));
        Assert.Equal([2500L, 2500L], Ranking(StatsArea.Projects, path: path).Rows.Select(r => r.Answers));
    }


    private static string NewDb(TempDir tmp, params StatsAnswerRow[] answers)
    {
        var path = StatsPaths.ForTesting(tmp.Combine("stats"));
        using var store = StatsStore.Open(path, out _, out _);
        store.Commit(new StatsBatch(D.ProjectAlpha, [], [(D.S1, D.CwdAlpha)], answers.ToList(), [], [], [], []));
        return path;
    }

    private static readonly StatsUsage One = new(1000, 0, 0, 0, 100);

    [Fact]
    public void Anteil_Haupt_und_Agenten_ist_null_Prozent_wenn_kein_Modell_bekannt_ist()
    {
        using var tmp = new TempDir();
        var path = NewDb(tmp,
            new("k1", D.S1, Today, true, false, "", D.Unknown, 0, null, One),
            new("k2", D.S1, Today, false, true, "Explore", D.Unknown, 0, null, One));
        var s = Summary(Days7, path: path);
        Assert.Equal(2, s.Answers);
        Assert.Equal((0m, 0m), (s.MainShare, s.AgentShare));
    }

    [Fact]
    public void Tage_nach_heute_zaehlen_bei_heute_7d_30d_aber_nicht_bei_gestern_und_von_bis()
    {
        using var tmp = new TempDir();
        var path = NewDb(tmp,
            new("k1", D.S1, Today, true, false, "", D.Sonnet, 0, null, One),
            new("k2", D.S1, Today.AddDays(1), true, false, "", D.Sonnet, 0, null, One));
        foreach (var p in new[] { "today", "7d", "30d" })
        {
            var r = StatsRange.Parse(p, null, null, null, Today, null, out var err);
            Assert.Null(err);
            Assert.Equal(2, Summary(r!, path: path).Answers);
            Assert.Equal(2, Series(r!, "day", "none", path: path).Rows.Sum(x => x.Answers));
        }
        var closed = StatsRange.Parse("yesterday", null, null, null, Today.AddDays(1), null, out _)!;
        Assert.Equal(1, Summary(closed, path: path).Answers);
        var dated = StatsRange.Parse(null, null, "2026-11-19", "2026-11-20", Today, null, out _)!;
        Assert.Equal(1, Summary(dated, path: path).Answers);
    }

    [Fact]
    public void Known_fuehrt_eine_Sitzung_in_zwei_Schreibweisen_nur_einmal()
    {
        using var tmp = new TempDir();
        var path = StatsPaths.ForTesting(tmp.Combine("stats"));
        using (var store = StatsStore.Open(path, out _, out _))
        {
            store.Commit(new StatsBatch(D.ProjectAlpha, [], [("ABCDEF12-x", D.CwdAlpha)], [], [], [], [], []));
            store.Commit(new StatsBatch(D.ProjectBeta, [], [("abcdef12-x", D.CwdBeta)], [], [], [], [], []));
        }
        var known = Read(StatsQuery.Known, path);
        Assert.Equal(["ABCDEF12-x"], known.SessionIds);
    }

    [Fact]
    public void Verlauf_trennt_feste_Gruppen_von_gleich_lautenden_Werten()
    {
        using var tmp = new TempDir();
        var path = NewDb(tmp,
            new("k1", D.S1, Today, true, false, "", D.Sonnet, 0, null, One),
            new("k2", D.S1, Today, false, true, StatsTexts.SeriesMain, D.Sonnet, 0, "high", One),
            new("k3", D.S1, Today, false, true, StatsTexts.SeriesUnknown, D.Sonnet, 0, StatsTexts.NoEffort, One),
            new("k4", D.S1, Today, true, false, "", D.Unknown, 0, null, One));

        var byAgent = Series(Days7, "day", "agent", path: path);
        Assert.Equal(4, byAgent.Rows.Count);
        Assert.Equal(3, byAgent.Rows.Count(r => r.Share is not null));
        Assert.Equal(4L, byAgent.Rows.Sum(r => r.Answers));
        Assert.Equal(100m, Math.Round(byAgent.Rows.Sum(r => r.Share ?? 0), 10));
        Assert.Equal([StatsTexts.SeriesMain, StatsTexts.SeriesMain, StatsTexts.SeriesUnknown, StatsTexts.SeriesUnknown],
            byAgent.Rows.Select(r => r.Group).Order(StringComparer.Ordinal).ToList());

        var byEffort = Series(Days7, "day", "effort", path: path);
        Assert.Equal(4, byEffort.Rows.Count);
        Assert.Equal(100m, Math.Round(byEffort.Rows.Sum(r => r.Share ?? 0), 10));
        Assert.Equal(2, byEffort.Rows.Count(r => r.Group == StatsTexts.NoEffort));
    }
}
