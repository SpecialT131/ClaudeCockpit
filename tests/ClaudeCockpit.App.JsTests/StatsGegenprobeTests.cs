// StatsGegenprobeTests.cs – Gegenprobe: StatsQuery/StatsMath (C#, Statistik für Claude) liefern dieselben Zahlen wie die Seite der Zentrale
// Zweck: Derselbe künstliche Datensatz (StatsTestData aus Core.Tests, als Link eingebunden) liegt in einer stats.db im Temp-Ordner.
//        (a) StatsStore.Overview → HostMessages.CentralStats (genau die Nachricht, die der Host der Seite schickt) → normalizeStats/statsView
//        der Seite; (b) StatsReader + StatsQuery. Verglichen werden je Umfang × Zeitraum der Überblick (Antworten, Antworten in
//        Agenten, Token je Art, Anteil Haupt/Agenten, Cache, Grundlast, Kontext höchstens, Unbekannte) und die Ranglisten projects,
//        sessions, models, model_effort, efforts (Antworten), agents, tools, mcp, skills und files.
//        Umfänge: alle Projekte, zwei Projekte, jede der fünf Sitzungen; Zeiträume heute, 7 Tage, 30 Tage, alle (Tage vor heute − 40 sind in der Nachricht zusammengefasst);
//        zwei Kataloge (voll; ohne Fenster und Efforts, ein Modell fehlt) und ein Datensatz mit Gleichständen (gleich gebaute Zeilen).
//        Die Seite ohne Titel und ohne Namen des Bands aufrufen.
// Stand: 2026-12-02
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Stats;
using Jint;
using D = ClaudeCockpit.Core.Tests.StatsTestData;

namespace ClaudeCockpit.App.JsTests;

public sealed class StatsGegenprobeTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 20);   // ein Freitag
    private static readonly DateOnly RecentFrom = Today.AddDays(-CentralStats.RecentDays);
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly long NowMs = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.FromHours(1)).ToUnixTimeMilliseconds();
    private static readonly string[] Periods = ["today", "7d", "30d", "all"];
    private static readonly StatsArea[] Areas =
    [
        StatsArea.Projects, StatsArea.Sessions, StatsArea.Models, StatsArea.Efforts, StatsArea.ModelEffort, StatsArea.Agents,
        StatsArea.Tools, StatsArea.Mcp, StatsArea.Skills, StatsArea.Files,
    ];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cockpit-gegenprobe-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ------------------------------------------------------------------ Umfänge und Kataloge

    private sealed record Scope(string Name, string JsKey, StatsFilter Filter, string Kind);

    private static StatsFilter OnlyFolder(string cwd) => new(StatsFilter.FolderKey(cwd), null, null, null, null, StatsWho.All);
    private static StatsFilter OnlySession(string id) => new(null, id, null, null, null, StatsWho.All);

    private static Scope AllProjects() => new("alle", "all", new StatsFilter(null, null, null, null, null, StatsWho.All), "all");

    private static Scope ProjectOf(string name, string cwd) =>
        new("Projekt " + name, "p:" + StatsFilter.FolderKey(cwd), OnlyFolder(cwd), "folder");

    private static Scope SessionOf(string id) => new("Sitzung " + id[..8], "s:" + id, OnlySession(id), "session");

    private static readonly IReadOnlyList<StatsModelInfo> FullCatalog = D.Catalog;

    /// <summary>Katalog ohne Fenster und Efforts, Haiku fehlt ganz: Kontext in Token ohne Prozent, Efforts nach Zeichen.</summary>
    private static readonly IReadOnlyList<StatsModelInfo> ThinCatalog = [new(D.Sonnet, "Sonnet 4.5", null, null)];

    private static List<CatalogModel> CatalogOf(IReadOnlyList<StatsModelInfo> catalog) =>
        catalog.Select(m => new CatalogModel(m.Id, m.Name, m.Window, m.Efforts ?? [])).ToList();

    // ------------------------------------------------------------------ Seite (Jint)

    private sealed class Page
    {
        public required JsModule Js { get; init; }

        public JsonDocument View(string scopeKey, string period)
        {
            var script = $"JSON.stringify(statsView(__state, statsScope({JsonSerializer.Serialize(scopeKey)}, {{}}), " +
                         $"{{ period: '{period}', now: {NowMs.ToString(CultureInfo.InvariantCulture)} }}))";
            return JsonDocument.Parse(Js.Evaluate(script).AsString());
        }
    }

    private static Page BuildPage(string dbPath, IReadOnlyList<StatsModelInfo> catalog)
    {
        string message;
        using (var store = StatsStore.Open(dbPath, out _, out _))
        {
            var overview = store.Overview(RecentFrom);
            message = HostMessages.CentralStats(overview, new StatsView(false, false, false, true, RecentFrom, CatalogOf(catalog)));
        }
        var js = JsModule.Load(Berlin, "central-stats-format.js");
        js.Engine.SetValue("__msg", message);
        js.Evaluate("globalThis.__state = normalizeStats(JSON.parse(__msg)); 0");
        return new Page { Js = js };
    }

    // ------------------------------------------------------------------ C#

    private sealed record Cs(StatsSummary Summary, Dictionary<StatsArea, StatsRanking> Rankings);

    private static Cs Query(string dbPath, Scope scope, string period, IReadOnlyList<StatsModelInfo> catalog)
    {
        var range = StatsRange.Parse(period, null, null, null, Today, null, out var error);
        Assert.True(range is not null, error);
        var cs = StatsReader.Read(dbPath, (c, t) => new Cs(
            StatsQuery.Summary(c, t, range, scope.Filter, catalog, RecentFrom),
            Areas.ToDictionary(a => a, a => StatsQuery.Ranking(c, t, range, scope.Filter, catalog, RecentFrom, a, "share", StatsQuery.MaxLimit))),
            out var problem, out _);
        Assert.Null(problem);
        return cs!;
    }

    // ------------------------------------------------------------------ Vergleich

    private sealed class Fails(string context)
    {
        public List<string> List { get; } = [];
        public void Add(string what, object? js, object? cs) => List.Add($"{context} | {what}: Seite {Show(js)}, C# {Show(cs)}");
    }

    private static string Show(object? v) => v switch
    {
        null => "null",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        IEnumerable<object?> e => "[" + string.Join(", ", e.Select(Show)) + "]",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    private static void Eq<T>(Fails f, string what, T js, T cs)
    {
        if (!EqualityComparer<T>.Default.Equals(js, cs)) f.Add(what, js, cs);
    }

    /// <summary>Anteile: 1e-9 relativ (JS double, C# decimal), null nur gegen null.</summary>
    private static void Near(Fails f, string what, double? js, decimal? cs)
    {
        if (js is null || cs is null)
        {
            if (js is not null || cs is not null) f.Add(what, js, cs);
            return;
        }
        var c = (double)cs.Value;
        if (Math.Abs(js.Value - c) > 1e-9 * Math.Max(1d, Math.Max(Math.Abs(js.Value), Math.Abs(c)))) f.Add(what, js, cs);
    }

    private static double? Num(JsonElement e) => e.ValueKind == JsonValueKind.Null ? null : e.GetDouble();
    private static long? Count(JsonElement e) => e.ValueKind == JsonValueKind.Null ? null : (long)Math.Round(e.GetDouble());
    private static string? Str(JsonElement e) => e.ValueKind == JsonValueKind.Null ? null : e.GetString();

    private sealed record Row(string Key, string? Name, double? Share, long Answers, long[]? Tokens, double? Cache, long? Calls, long? Est,
        long? Images, long? Runs);

    private static long[] TokensOf(JsonElement t) =>
        [Count(t.GetProperty("input")) ?? 0, Count(t.GetProperty("write")) ?? 0, Count(t.GetProperty("read")) ?? 0, Count(t.GetProperty("out")) ?? 0];

    private static Row ExactJs(JsonElement r, Func<string?, string> key) =>
        new(key(Str(r.GetProperty("key"))), Str(r.GetProperty("name")), Num(r.GetProperty("share")), Count(r.GetProperty("answers")) ?? 0,
            TokensOf(r.GetProperty("tokens")), Num(r.GetProperty("cache")), null, null, null,
            r.TryGetProperty("runs", out var runs) ? Count(runs) : null);

    private static Row EstJs(JsonElement r) =>
        new(Str(r.GetProperty("key")) ?? "", Str(r.GetProperty("name")), Num(r.GetProperty("share")), 0, null, null, Count(r.GetProperty("calls")),
            Count(r.GetProperty("est")), Count(r.GetProperty("images")), null);

    private static Row Of(StatsRankRow r) =>
        new(r.Key, r.Name, r.Share is { } s ? (double)s : null, r.Answers,
            r.Tokens is { } t ? [t.Input, t.Write, t.Read, t.Out] : null, r.Cache is { } c ? (double)c : null, r.Calls, r.Est, r.Images, r.Runs);

    private static void Rows(Fails f, string area, IReadOnlyList<Row> js, IReadOnlyList<Row> cs, bool exact, bool names = true, bool tokensKnown = true)
    {
        var jsKeys = js.Select(r => r.Key).ToList();
        var csKeys = cs.Select(r => r.Key).ToList();
        if (!jsKeys.SequenceEqual(csKeys, StringComparer.Ordinal))
        {
            f.Add(area + " Schlüssel und Folge", jsKeys.Select(k => k.Replace('\0', '|')).ToList(), csKeys.Select(k => k.Replace('\0', '|')).ToList());
            return;
        }
        for (var i = 0; i < js.Count; i++)
        {
            var j = js[i];
            var c = cs[i];
            var at = $"{area}[{j.Key.Replace('\0', '|')}]";
            if (names) Eq(f, at + " Name", j.Name, c.Name);
            Near(f, at + " Anteil", j.Share, (decimal?)c.Share);
            if (exact)
            {
                Eq(f, at + " Antworten", j.Answers, c.Answers);
                if (!tokensKnown) continue;
                Eq(f, at + " Token", string.Join(",", j.Tokens!), string.Join(",", c.Tokens!));
                Near(f, at + " Cache", j.Cache, (decimal?)c.Cache);
                Eq(f, at + " Läufe", j.Runs, c.Runs);
            }
            else
            {
                Eq(f, at + " Aufrufe", j.Calls, c.Calls);
                Eq(f, at + " ≈", j.Est, c.Est);
                Eq(f, at + " Bilder", j.Images, c.Images);
            }
        }
    }

    private static void CompareAll(Fails f, JsonElement view, Cs cs, Scope scope)
    {
        var o = view.GetProperty("overview");
        var s = cs.Summary;

        // Überblick
        Eq(f, "Antworten", Count(o.GetProperty("answers")), (long?)s.Answers);
        Eq(f, "Antworten in Agenten", Count(o.GetProperty("agentAnswers")), (long?)s.AgentAnswers);
        var tk = TokensOf(o.GetProperty("tokens"));
        Eq(f, "Token", string.Join(",", tk), string.Join(",", s.Tokens.Input, s.Tokens.Write, s.Tokens.Read, s.Tokens.Out));
        var agentShare = Num(view.GetProperty("agents").GetProperty("share"));
        var anyKnown = Num(o.GetProperty("total")) > 0;
        // Ohne Antwort im Umfang zeigt die Seite einen leeren Zustand statt des Überblicks (ihr Anteil ist dann 0); C# meldet „keine Angabe“. Mit Antworten gilt die Zahl der Seite.
        if (s.Answers == 0) { Eq(f, "Anteil Agenten ohne Antworten", (decimal?)null, s.AgentShare); Eq(f, "Anteil Hauptsitzung ohne Antworten", (decimal?)null, s.MainShare); }
        else Near(f, "Anteil Agenten", agentShare, s.AgentShare);
        // Die Seite zeigt nur den Anteil der Agenten; der Anteil der Hauptsitzung ist dort 100 − Anteil Agenten (ohne bekannte Antwort 0).
        if (s.Answers > 0) Near(f, "Anteil Hauptsitzung", anyKnown ? 100 - agentShare : 0, s.MainShare);
        Near(f, "Aus dem Cache", Num(o.GetProperty("cache")), s.Cache);
        var b = o.GetProperty("baseline");
        var session = scope.Kind == "session";
        Near(f, "Grundlast Anteil", Num(b.GetProperty("share")), s.BaselineShare);
        var avg = session ? Num(b.GetProperty("value")) : Num(b.GetProperty("avg"));
        Eq(f, "Grundlast Ø", avg is { } a ? (long?)Math.Round(a, MidpointRounding.AwayFromZero) : null, s.BaselineAvg);
        Eq(f, "Grundlast höchstens", session ? Count(b.GetProperty("value")) : Count(b.GetProperty("max")), s.BaselineMax);
        Eq(f, "Kontext höchstens", Count(b.GetProperty("contextMax")), s.ContextMax);
        Near(f, "Kontext Prozent", Num(b.GetProperty("contextPercent")), s.ContextPercent);
        var unknown = o.GetProperty("unknown");
        var jsIds = unknown.GetProperty("ids").EnumerateArray().Select(e => e.GetString()!).ToList();
        Eq(f, "Unbekannte Modelle", string.Join(",", jsIds), string.Join(",", s.Unknown.Select(u => u.Id)));
        Eq(f, "Unbekannte Antworten", Count(unknown.GetProperty("answers")) ?? 0, s.Unknown.Sum(u => u.Answers));

        // Ranglisten
        string Strip(string? k, string prefix) => k is null ? "" : k.StartsWith(prefix, StringComparison.Ordinal) ? k[prefix.Length..] : k;
        var projects = view.GetProperty("projects");
        if (projects.ValueKind == JsonValueKind.Object)
            Rows(f, "projects", projects.GetProperty("rows").EnumerateArray().Select(r => ExactJs(r, k => Strip(k, "p:"))).ToList(),
                cs.Rankings[StatsArea.Projects].Rows.Select(Of).ToList(), true);
        var sessions = view.GetProperty("sessions");
        if (sessions.ValueKind == JsonValueKind.Object)
            Rows(f, "sessions", sessions.GetProperty("rows").EnumerateArray().Select(r => ExactJs(r, k => Strip(k, "s:"))).ToList(),
                cs.Rankings[StatsArea.Sessions].Rows.Select(Of).ToList(), true);
        Rows(f, "models", view.GetProperty("models").GetProperty("rows").EnumerateArray().Select(r => ExactJs(r, k => k ?? "")).ToList(),
            cs.Rankings[StatsArea.Models].Rows.Select(Of).ToList(), true);
        Rows(f, "agents", view.GetProperty("agents").GetProperty("rows").EnumerateArray().Select(r => ExactJs(r, k => k ?? "")).ToList(),
            cs.Rankings[StatsArea.Agents].Rows.Select(Of).ToList(), true);
        Rows(f, "tools", view.GetProperty("tools").GetProperty("rows").EnumerateArray().Select(EstJs).ToList(),
            cs.Rankings[StatsArea.Tools].Rows.Select(Of).ToList(), false);
        Rows(f, "mcp", view.GetProperty("mcp").GetProperty("rows").EnumerateArray().Select(EstJs).ToList(),
            cs.Rankings[StatsArea.Mcp].Rows.Select(Of).ToList(), false);
        Rows(f, "skills", view.GetProperty("skills").GetProperty("rows").EnumerateArray().Select(EstJs).ToList(),
            cs.Rankings[StatsArea.Skills].Rows.Select(Of).ToList(), false);
        Rows(f, "files", view.GetProperty("files").GetProperty("rows").EnumerateArray().Select(EstJs).ToList(),
            cs.Rankings[StatsArea.Files].Rows.Select(Of).ToList(), false);

        // Modell × Effort: Zeilen je Modell in der Folge der Seite, darin die Spalten; nur gefüllte Zellen
        var pair = view.GetProperty("pair");
        var jsPairs = new List<(string Key, double? Share, long Answers)>();
        var perEffort = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var row in pair.GetProperty("rows").EnumerateArray())
        {
            var model = row.GetProperty("key").GetString()!;
            foreach (var cell in row.GetProperty("cells").EnumerateArray())
            {
                if (cell.GetProperty("empty").GetBoolean()) continue;
                var effort = cell.GetProperty("key").GetString()!;
                var answers = Count(cell.GetProperty("answers")) ?? 0;
                jsPairs.Add((model + "\0" + effort, Num(cell.GetProperty("share")), answers));
                perEffort[effort] = perEffort.GetValueOrDefault(effort) + answers;
            }
        }
        Rows(f, "model_effort", jsPairs.Select(p => new Row(p.Key, null, p.Share, p.Answers, null, null, null, null, null, null)).ToList(),
            cs.Rankings[StatsArea.ModelEffort].Rows.Select(r => Of(r) with { Tokens = null }).ToList(), true, names: false, tokensKnown: false);
        // Efforts: die Seite hat keine eigene Liste, ihre Summe je Spalte ist die Antwortzahl (Folge nach Schlüssel)
        var jsEfforts = perEffort.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Key}={e.Value}").ToList();
        var csEfforts = cs.Rankings[StatsArea.Efforts].Rows.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key}={r.Answers}").ToList();
        Eq(f, "efforts Antworten je Schlüssel", string.Join(",", jsEfforts), string.Join(",", csEfforts));
    }

    private static List<string> Run(string dbPath, IReadOnlyList<StatsModelInfo> catalog, IReadOnlyList<Scope> scopes, string catalogName)
    {
        var page = BuildPage(dbPath, catalog);
        var fails = new List<string>();
        foreach (var scope in scopes)
        {
            foreach (var period in Periods)
            {
                var f = new Fails($"{catalogName} | {scope.Name} | {period}");
                using var view = page.View(scope.JsKey, period);
                CompareAll(f, view.RootElement, Query(dbPath, scope, period, catalog), scope);
                fails.AddRange(f.List);
            }
        }
        return fails;
    }

    // ------------------------------------------------------------------ Tests

    private string MainDb()
    {
        var path = StatsPaths.ForTesting(Path.Combine(_folder, "haupt"));
        D.Create(path, Today);
        return path;
    }

    private static List<Scope> MainScopes() =>
    [
        AllProjects(), ProjectOf("Alpha", D.CwdAlpha), ProjectOf("Beta", D.CwdBeta),
        SessionOf(D.S1), SessionOf(D.S2), SessionOf(D.S3), SessionOf(D.S4), SessionOf(D.S5),
    ];

    [Fact]   // dieselben Summen, Anteile (Toleranz) und Folgen wie die Seite; „Alle“ mit Tagen vor heute − 40, Sitzung ohne cwd, unbekanntes Modell
    public void Hauptdatensatz_voller_Katalog_alle_Umfaenge_und_Zeitraeume()
    {
        var fails = Run(MainDb(), FullCatalog, MainScopes(), "voll");
        Assert.True(fails.Count == 0, $"{fails.Count} Abweichungen:\n" + string.Join("\n", fails.Take(40)));
    }

    [Fact]   // Fenster fehlen, ein Modell fehlt im Katalog, Efforts ohne Katalog: Kontext nur in Token, Spalten nach Zeichen
    public void Hauptdatensatz_Katalog_ohne_Fenster_und_Efforts()
    {
        var fails = Run(MainDb(), ThinCatalog, MainScopes(), "dünn");
        Assert.True(fails.Count == 0, $"{fails.Count} Abweichungen:\n" + string.Join("\n", fails.Take(40)));
    }

    // ------------------------------------------------------------------ Gleichstände

    private const string TieSonnet = D.Sonnet;

    /// <summary>Gleich gebaute Zeilen (gleiche Token je Art, gleiches Modell): Gleichstand im Gewicht, in ≈ und in Aufrufen; die Folge
    /// entscheidet dann nur der Name (nameKey, dann Zeichen, dann Schlüssel).</summary>
    private string TieDb()
    {
        var path = StatsPaths.ForTesting(Path.Combine(_folder, "gleichstand"));
        using var store = StatsStore.Open(path, out _, out _);
        var usage = new StatsUsage(1000, 0, 0, 10_000, 500);

        StatsAnswerRow Main(string key, string sid, int back, string model, string? effort) => Answer(key, sid, back, true, "", model, effort);
        StatsAnswerRow Agent(string key, string sid, int back, string type, string model, string? effort) => Answer(key, sid, back, false, type, model, effort);
        StatsAnswerRow Answer(string key, string sid, int back, bool main, string type, string model, string? effort) =>
            new(key, sid, Today.AddDays(-back), main, !main, type, model, StatsAnswerRow.TierOf(usage), effort, usage,
                new DateTimeOffset(Today.AddDays(-back).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero));
        StatsToolUseRow Use(string id, string sid, string kind, string key, string? file = null, bool byUser = false) =>
            new(id, sid, Today, kind, key, file, false, byUser);

        string[] ids = ["a0000001-0000-4000-8000-000000000001", "a0000002-0000-4000-8000-000000000002", "a0000003-0000-4000-8000-000000000003",
                        "a0000004-0000-4000-8000-000000000004", "b0000005-0000-4000-8000-000000000005", "b0000006-0000-4000-8000-000000000006",
                        "a0000001-0000-4000-8000-000000000000"];   // gleiche ersten 8 Zeichen wie ids[0], gleich gebaut, Schlüssel kleiner, später angelegt
        // Projekte X und Y (je zwei gleich gebaute Sitzungen, gleiche Agentenarten), Projekt Z mit zwei unbekannten Modellen gleicher Menge
        var x = new StatsBatch("C--tie-X", [], [(ids[0], @"C:\tie\X"), (ids[1], @"C:\tie\X"), (ids[6], @"C:\tie\X")],
            [Main("x1", ids[0], 0, TieSonnet, "high"), Agent("x2", ids[0], 0, "worker", TieSonnet, "high"), Agent("x3", ids[0], 0, "Alpha", TieSonnet, "high"),
             Main("x4", ids[1], 0, TieSonnet, "high"), Agent("x5", ids[1], 0, "worker", TieSonnet, "high"), Agent("x6", ids[1], 0, "alpha", TieSonnet, "high"),
             Main("x7", ids[6], 0, TieSonnet, "high"), Agent("x8", ids[6], 0, "worker", TieSonnet, "high"), Agent("x9", ids[6], 0, "Alpha", TieSonnet, "high")],
            [Use("tx1", ids[0], "tool", "Bash"), Use("tx2", ids[0], "tool", "bash"), Use("tx3", ids[0], "tool", "Ärger"), Use("tx4", ids[0], "tool", "Zeta"),
             Use("tx5", ids[0], "tool", "Read", "src/Ärger.cs"), Use("tx7", ids[0], "skill", "a"),
             Use("tx8", ids[0], "skill", "A"), Use("tx9", ids[0], "mcp", "s2/x"), Use("tx10", ids[0], "mcp", "s1/y"), Use("tx11", ids[0], "mcp", "s1/x"),
             Use("tx12", ids[1], "tool", "Bash"), Use("tx13", ids[1], "skill", "a", byUser: true), Use("tx14", ids[0], "tool", "Arh"),
             Use("tx15", ids[0], "tool", "Straße"), Use("tx16", ids[0], "tool", "Strassf")],
            [.. new[] { "tx1", "tx2", "tx3", "tx4", "tx5", "tx7", "tx8", "tx9", "tx10", "tx11", "tx12", "tx13", "tx14", "tx15", "tx16" }.Select(i => new StatsToolResult(i, 400, 0))],
            [new("agent-x1", ids[0], Today, "worker"), new("agent-x2", ids[1], Today, "worker"), new("agent-x3", ids[1], Today, "alpha")], []);
        var y = new StatsBatch("C--tie-Y", [], [(ids[2], @"C:\tie\Y"), (ids[3], @"C:\tie\Y")],
            [Main("y1", ids[2], 0, TieSonnet, "high"), Agent("y2", ids[2], 0, "worker", TieSonnet, "high"),
             Main("y4", ids[3], 0, TieSonnet, "high"), Agent("y5", ids[3], 0, "worker", TieSonnet, "high")],
            [Use("ty1", ids[2], "tool", "Read", "src/arger.cs"), Use("ty3", ids[2], "tool", "Bash")],
            [new("ty1", 400, 0), new("ty3", 400, 0)], [], []);
        var z = new StatsBatch("C--tie-Z", [], [(ids[4], @"C:\tie\z"), (ids[5], null)],
            [Main("z1", ids[4], 0, "claude-zukunft-b", "high"), Main("z2", ids[4], 0, "claude-zukunft-a", "high"),
             Main("z3", ids[5], 0, "claude-zukunft-a", null), Main("z4", ids[5], 0, "claude-zukunft-b", null)],
            [], [], [], []);
        store.Commit(x);
        store.Commit(y);
        store.Commit(z);
        return path;
    }

    [Fact]   // Gleichstand: Projekte, Sitzungen, Agentenarten, Werkzeuge, Skills, MCP, Dateien, unbekannte Modelle – Folge wie die Seite
    public void Gleichstand_gleich_gebaute_Zeilen_gleiche_Folge()
    {
        List<Scope> scopes = [AllProjects(), ProjectOf("X", @"C:\tie\X"), ProjectOf("Y", @"C:\tie\Y"), ProjectOf("Z", @"C:\tie\z"), SessionOf("a0000001-0000-4000-8000-000000000001")];
        var fails = Run(TieDb(), FullCatalog, scopes, "Gleichstand");
        Assert.True(fails.Count == 0, $"{fails.Count} Abweichungen:\n" + string.Join("\n", fails.Take(40)));
    }
}
