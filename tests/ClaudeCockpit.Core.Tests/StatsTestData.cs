// StatsTestData.cs – künstliche stats.db für die Statistik für Claude (MCP)
// Stand: 2026-12-09
using ClaudeCockpit.Core.Stats;

namespace ClaudeCockpit.Core.Tests;

internal static class StatsTestData
{
    public const string Sonnet = "claude-sonnet-4-5";
    public const string Haiku = "claude-haiku-5-5";
    public const string Unknown = "claude-zukunft-9";

    public const string S1 = "a1111111-0000-4000-8000-000000000001";
    public const string S2 = "a2222222-0000-4000-8000-000000000002";
    public const string S3 = "b3333333-0000-4000-8000-000000000003";
    public const string S4 = "b4444444-0000-4000-8000-000000000004";
    public const string S5 = "c5555555-0000-4000-8000-000000000005";

    public const string CwdAlpha = @"C:\proj\alpha";
    public const string CwdAlphaOther = "c:/proj/alpha/";
    public const string CwdBeta = @"C:\Proj\Beta";

    public const string ProjectAlpha = "C--proj-alpha";
    public const string ProjectBeta = "C--proj-beta";
    public const string ProjectGamma = "C--proj-gamma";

    public const string FilePath = "src/a.cs";

    /// <summary>Katalog wie im Stand der Zentrale: Fenster und Efforts (Folge wie bei Claude).</summary>
    public static IReadOnlyList<StatsModelInfo> Catalog { get; } =
    [
        new(Sonnet, "Sonnet 4.5", 200_000, ["low", "medium", "high"]),
        new(Haiku, "Haiku 5.5", 300_000, ["low", "high"]),
    ];

    /// <summary>Legt die Datei <paramref name="dbPath"/> (Ordner wird angelegt) mit dem Datensatz an; „heute“ = <paramref name="today"/>.</summary>
    public static void Create(string dbPath, DateOnly today)
    {
        using var store = StatsStore.Open(dbPath, out _, out _);
        foreach (var batch in Batches(today)) store.Commit(batch);
    }

    /// <summary>Die drei Stücke (je Projekt eins) des Datensatzes.</summary>
    public static IReadOnlyList<StatsBatch> Batches(DateOnly today)
    {
        DateOnly D(int back) => today.AddDays(-back);
        StatsAnswerRow Main(string key, string sid, int back, string model, string? effort, long i, long w5, long w1h, long r, long o) =>
            Answer(key, sid, D(back), main: true, agentType: "", model, effort, new StatsUsage(i, w5, w1h, r, o));
        StatsAnswerRow Agent(string key, string sid, int back, string type, string model, string? effort, long i, long w5, long w1h, long r, long o) =>
            Answer(key, sid, D(back), main: false, agentType: type, model, effort, new StatsUsage(i, w5, w1h, r, o));
        StatsToolUseRow Use(string id, string sid, int back, string kind, string key, string? file = null, bool inAgent = false, bool byUser = false) =>
            new(id, sid, D(back), kind, key, file, inAgent, byUser);

        var alpha = new StatsBatch(ProjectAlpha, [], [(S1, CwdAlpha), (S2, CwdAlphaOther)],
            [
                Main("a3", S1, 1, Haiku, null, 2000, 0, 0, 120_000, 1000),
                Main("a1", S1, 0, Sonnet, "high", 1000, 2000, 0, 10_000, 500),
                Agent("a2", S1, 0, "code-reviewer", Sonnet, "high", 500, 1000, 0, 4000, 200),
                Main("a4", S2, 3, Unknown, "low", 3000, 0, 0, 0, 700),       // 3 000
                Main("a5", S2, 3, Sonnet, "low", 100, 0, 1000, 2000, 100),
            ],
            [
                Use("t1", S1, 0, "tool", "Bash"),
                Use("t2", S1, 0, "tool", "Read", FilePath),
                Use("t3", S2, 3, "tool", "Read", FilePath),
                Use("t5", S1, 0, "mcp", "github/create_issue", inAgent: true),
                Use("u:skill1", S1, 0, "skill", "superpowers:brainstorming", byUser: true),
                Use("t12", S2, 3, "tool", "Glob"),
            ],
            [new("t1", 4002, 0), new("t2", 800, 0), new("t3", 400, 0), new("t5", 2000, 0), new("u:skill1", 20_000, 0), new("t12", 0, 1)],
            [new("agent-a1", S1, D(0), "code-reviewer")],
            []);

        var beta = new StatsBatch(ProjectBeta, [], [(S3, CwdBeta), (S4, CwdBeta)],
            [
                Main("a6", S3, 0, Haiku, "medium", 10_000, 4000, 0, 20_000, 2000),   // 34 000
                Main("a12", S3, 0, Sonnet, "high", 0, 0, 0, 150_000, 1000),
                Agent("a7", S3, 10, "", Haiku, "medium", 5000, 0, 0, 0, 1000),
                Main("a9", S4, 45, Sonnet, "high", 2000, 0, 0, 0, 200),             // 2 000
                Main("a8", S4, 35, Sonnet, "high", 1000, 0, 0, 0, 0),
            ],
            [
                Use("t4", S3, 0, "tool", "Read", FilePath),
                Use("t6", S3, 0, "mcp", "github/list_prs"),
                Use("t7", S4, 35, "mcp", "slack/post"),
                Use("t9", S3, 0, "skill", "review"),
                Use("t13", S3, 0, "tool", "Write"),
                Use("t14", S3, 0, "tool", "Edit"),
            ],
            [new("t4", 1200, 0), new("t6", 1000, 0), new("t7", 100, 0), new("t9", 4000, 0), new("t13", 400, 0), new("t14", 400, 0)],
            [new("agent-a2", S3, D(10), ""), new("agent-a3", S4, D(35), "test-runner")],
            []);

        var gamma = new StatsBatch(ProjectGamma, [], [(S5, null)],
            [
                Main("a10", S5, 60, Haiku, null, 4000, 0, 0, 0, 400),               // 4 000
                Agent("a11", S5, 0, "code-reviewer", Unknown, null, 100, 0, 0, 0, 50),
            ],
            [Use("t10", S5, 45, "tool", "Bash"), Use("t11", S5, 60, "tool", "Bash")],
            [new("t10", 2, 0), new("t11", 2, 0)],
            [],
            []);

        return [alpha, beta, gamma];
    }

    /// <summary>Viele Sitzungen und Antworten (Projektfilter, Leistung): <paramref name="sessions"/> Sitzungen reihum auf
    /// <paramref name="projects"/> Projekte (cwd „C:\viel\p‹n›“), je Sitzung <paramref name="answersPerSession"/> Antworten über
    /// <paramref name="days"/> Tage bis heute, drei Modelle (eins unbekannt), vier Efforts, jede vierte in einem Agenten; je
    /// Sitzung ein Werkzeugaufruf mit Ergebnis.</summary>
    public static void Many(string dbPath, DateOnly today, int sessions, int answersPerSession, int projects, int days = 60)
    {
        string[] models = [Sonnet, Haiku, Unknown];
        string?[] efforts = ["low", "medium", "high", null];
        using var store = StatsStore.Open(dbPath, out _, out _);
        for (var p = 0; p < projects; p++)
        {
            var sess = new List<(string, string?)>();
            var answers = new List<StatsAnswerRow>();
            var uses = new List<StatsToolUseRow>();
            var results = new List<StatsToolResult>();
            for (var s = p; s < sessions; s += projects)
            {
                var sid = $"{s:x8}-0000-4000-8000-{s:x12}";
                sess.Add((sid, $@"C:\viel\p{p}"));
                for (var a = 0; a < answersPerSession; a++)
                {
                    var n = s * answersPerSession + a;
                    var usage = new StatsUsage(100 + n % 900, n % 3 * 100, 0, 1000 + n % 5000, 50 + n % 400);
                    var day = today.AddDays(-(n % days));
                    answers.Add(Answer($"m{n}", sid, day, main: n % 4 != 0, agentType: n % 4 == 0 ? "worker" : "",
                        models[n % models.Length], efforts[n % efforts.Length], usage));
                }
                uses.Add(new StatsToolUseRow($"tu{s}", sid, today, "tool", "Bash", null, false, false));
                results.Add(new StatsToolResult($"tu{s}", 400 + s % 100, 0));
            }
            store.Commit(new StatsBatch($"C--viel-p{p}", [], sess, answers, uses, results, [], []));
        }
    }

    private static StatsAnswerRow Answer(string key, string sid, DateOnly day, bool main, string agentType, string model, string? effort, StatsUsage usage) =>
        new(key, sid, day, main, !main, agentType, model, StatsAnswerRow.TierOf(usage), effort, usage,
            new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero));
}
