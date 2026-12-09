// CentralStatsTests.cs – Regeln des Bereichs „Statistik“ der Zentrale (CentralStats) und seine Nachrichten Host → Seite
// Zweck: Stufe des Zählens nach Bereich und Lage, Grenze der einzeln
//        gezeigten Tage, Takt der Übersicht, erste Projekte des Durchgangs; Form von central-stats (Felder und Folge nach dem
//        Vertrag des Plans, nur vorkommende und bekannte Gewichte, gescheitert ohne Übersicht) und central-stats-reading.
// Stand: 2026-12-08
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CentralStatsTests
{
    // ---- Stufen und Takt

    [Fact]
    public void StageFor_minimiert_Off_Statistik_aktiv_Live_sonst_Watch()
    {
        foreach (var area in new[] { CentralAreas.Sessions, CentralAreas.Files, CentralAreas.Artifacts, CentralAreas.Tasks, CentralAreas.Stats })
        {
            foreach (var active in new[] { true, false })
                Assert.Equal(ArtifactsStage.Off, CentralStats.StageFor(area, true, active));
        }
        Assert.Equal(ArtifactsStage.Live, CentralStats.StageFor(CentralAreas.Stats, false, true));
        Assert.Equal(ArtifactsStage.Watch, CentralStats.StageFor(CentralAreas.Stats, false, false));   // Zentrale nicht aktiv
        foreach (var area in new[] { CentralAreas.Sessions, CentralAreas.Files, CentralAreas.Artifacts, CentralAreas.Tasks, "", "x" })
        {
            Assert.Equal(ArtifactsStage.Watch, CentralStats.StageFor(area, false, true));   // Bereich nicht gezeigt
            Assert.Equal(ArtifactsStage.Watch, CentralStats.StageFor(area, false, false));
        }
    }

    [Fact]
    public void RecentFrom_40_Tage_Ortszeit()
    {
        var utcPlus2 = TimeZoneInfo.CreateCustomTimeZone("t+2", TimeSpan.FromHours(2), "t+2", "t+2");
        // 23:30 UTC am 24.11. ist 01:30 am 25.11. in der Zeitzone: heute = 25.11., minus 40 Tage = 16.10.
        var now = new DateTimeOffset(2026, 11, 24, 23, 30, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2026, 10, 16), CentralStats.RecentFrom(now, utcPlus2));
        Assert.Equal(new DateOnly(2026, 10, 15), CentralStats.RecentFrom(now, TimeZoneInfo.Utc));
        // über den Jahreswechsel
        Assert.Equal(new DateOnly(2025, 12, 22), CentralStats.RecentFrom(new DateTimeOffset(2026, 1, 31, 12, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc));
        Assert.Throws<ArgumentNullException>(() => CentralStats.RecentFrom(now, null!));
    }

    [Fact]
    public void OverviewEvery_5_Sekunden()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), CentralStats.OverviewEvery);
    }

    // ---- erste Projekte

    private const string DirA = "C--Projekte-A", DirB = "C--Projekte-B";
    private static readonly string[] Known = ["C--Projekte-A", "C--Projekte-B", "C--Projekte-C"];

    private static string? DirOf(string scope, string? key) => (scope, key) switch
    {
        (CentralScopes.Project, @"C:\Projekte\A") => DirA,
        (CentralScopes.Session, "s-a1") => DirA,
        (CentralScopes.Session, "s-b") => DirB,
        _ => null,
    };

    [Fact]
    public void FirstProjects_Alle_leer_Projekt_Sitzung_Nebeneinander_angehaengt()
    {
        Assert.Empty(CentralStats.FirstProjects(CentralScopes.All, null, [], DirOf, Known));
        Assert.Empty(CentralStats.FirstProjects(null, null, [], DirOf, Known));
        Assert.Equal([DirA], CentralStats.FirstProjects(CentralScopes.Project, @"C:\Projekte\A", [], DirOf, Known));
        Assert.Equal([DirB], CentralStats.FirstProjects(CentralScopes.Session, "s-b", [], DirOf, Known));
        Assert.Equal([DirB, DirA], CentralStats.FirstProjects(CentralScopes.Side, null, ["s-b", "s-a1", "s-b"], DirOf, Known));
        // angehängtes Cockpit ohne Ordner und unbekanntes Projekt: keins
        Assert.Empty(CentralStats.FirstProjects(CentralScopes.Session, "pid:7", [], DirOf, Known));
        Assert.Empty(CentralStats.FirstProjects(CentralScopes.Project, @"C:\unbekannt", [], DirOf, Known));
    }

    // ---- central-stats

    private static readonly DateOnly Recent = new(2026, 10, 15);

    private static StatsOverview Overview() => new(Recent,
        [new StatsOverviewSession("s1", @"C:\p", 1234, new DateOnly(2026, 11, 3), new DateTimeOffset(2026, 11, 3, 10, 0, 5, TimeSpan.FromHours(1))),
         new StatsOverviewSession("s2", null, null, null, null)],
        [new StatsOverviewUsage(0, new DateOnly(2026, 11, 3), "all", "main", "claude-opus-4-1-20250805", 0, 3, 100, 200, 0, 5000, 300),
         new StatsOverviewUsage(0, null, "effort", "high", "claude-opus-4-1-20250805", 1, 1, 1, 2, 3, 4, 5),
         new StatsOverviewUsage(1, new DateOnly(2026, 11, 4), "all", "agent", "claude-unbekannt-9", 0, 2, 7, 8, 9, 10, 11),
         new StatsOverviewUsage(1, new DateOnly(2026, 11, 4), "agent", "", "claude-opus-4-1", 0, 1, 1, 1, 1, 1, 1)],
        [new StatsOverviewContext(0, new DateOnly(2026, 11, 3), 3, 90000, 40000)],
        [new StatsOverviewTool(0, new DateOnly(2026, 11, 3), "tool", "Read", false, 4, 1250, 1, true),
         new StatsOverviewTool(1, null, "file", "src/a.cs", true, 2, 0, 0, false)],
        [new StatsOverviewRun(0, new DateOnly(2026, 11, 3), "Explore", 6)]);

    private static StatsView View(bool failed = false, bool firstPass = false) => new(failed, Rebuilt: true, firstPass, Archive: true, Recent,
        [new CatalogModel("claude-opus-4-1", "Opus 4.1", 200000, ["low", "high"]), new CatalogModel("claude-x", "X", null, [])]);

    [Fact]
    public void CentralStats_Nachricht_Form_Felder_und_Reihenfolge()
    {
        using var doc = JsonDocument.Parse(HostMessages.CentralStats(Overview(), View(firstPass: true)));
        var root = doc.RootElement;
        Assert.Equal(["type", "failed", "rebuilt", "firstPass", "archive", "recentFrom", "weights", "catalog", "sessions", "usage", "context", "tools", "runs"],
            root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("central-stats", root.GetProperty("type").GetString());
        Assert.False(root.GetProperty("failed").GetBoolean());
        Assert.True(root.GetProperty("rebuilt").GetBoolean());
        Assert.True(root.GetProperty("firstPass").GetBoolean());
        Assert.True(root.GetProperty("archive").GetBoolean());
        Assert.Equal("2026-10-15", root.GetProperty("recentFrom").GetString());
        Assert.Equal(ModelWeights.Date, root.GetProperty("weights").GetProperty("date").GetString());

        var catalog = root.GetProperty("catalog");
        Assert.Equal(2, catalog.GetArrayLength());
        Assert.Equal(["id", "name", "window", "efforts"], catalog[0].EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("claude-opus-4-1", catalog[0].GetProperty("id").GetString());
        Assert.Equal(200000, catalog[0].GetProperty("window").GetInt64());
        Assert.Equal(["low", "high"], catalog[0].GetProperty("efforts").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(JsonValueKind.Null, catalog[1].GetProperty("window").ValueKind);   // Fenster darf fehlen
        Assert.Equal(0, catalog[1].GetProperty("efforts").GetArrayLength());

        var sessions = root.GetProperty("sessions");
        Assert.Equal(["id", "cwd", "baseline", "baselineDay", "last"], sessions[0].EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("s1", sessions[0].GetProperty("id").GetString());
        Assert.Equal(1234, sessions[0].GetProperty("baseline").GetInt64());
        Assert.Equal("2026-11-03", sessions[0].GetProperty("baselineDay").GetString());
        Assert.Equal("2026-11-03T09:00:05.000Z", sessions[0].GetProperty("last").GetString());   // UTC, ISO
        Assert.Equal(JsonValueKind.Null, sessions[1].GetProperty("cwd").ValueKind);
        Assert.Equal(JsonValueKind.Null, sessions[1].GetProperty("baseline").ValueKind);
        Assert.Equal(JsonValueKind.Null, sessions[1].GetProperty("baselineDay").ValueKind);
        Assert.Equal(JsonValueKind.Null, sessions[1].GetProperty("last").ValueKind);

        var usage = root.GetProperty("usage");
        Assert.Equal(4, usage.GetArrayLength());
        Assert.Equal("[0,\"2026-11-03\",\"all\",\"main\",\"claude-opus-4-1-20250805\",0,3,100,200,0,5000,300]", usage[0].GetRawText());
        Assert.Equal("[0,null,\"effort\",\"high\",\"claude-opus-4-1-20250805\",1,1,1,2,3,4,5]", usage[1].GetRawText());   // day null = vor recentFrom

        Assert.Equal("[[0,\"2026-11-03\",3,90000,40000]]", root.GetProperty("context").GetRawText());
        // est ganze Zahl, agent und byUser als 0/1
        Assert.Equal("[[0,\"2026-11-03\",\"tool\",\"Read\",0,4,1250,1,1],[1,null,\"file\",\"src/a.cs\",1,2,0,0,0]]", root.GetProperty("tools").GetRawText());
        Assert.Equal("[[0,\"2026-11-03\",\"Explore\",6]]", root.GetProperty("runs").GetRawText());
    }

    [Fact]
    public void CentralStats_nur_vorkommende_bekannte_Gewichte()
    {
        using var doc = JsonDocument.Parse(HostMessages.CentralStats(Overview(), View()));
        var models = doc.RootElement.GetProperty("weights").GetProperty("models");
        // vorkommend und bekannt: die beiden Opus-Kennungen; „claude-unbekannt-9“ kommt vor, ist aber unbekannt
        Assert.Equal(["claude-opus-4-1-20250805", "claude-opus-4-1"], models.EnumerateObject().Select(p => p.Name).ToArray());
        var m = models.GetProperty("claude-opus-4-1");
        var known = ModelWeights.Find("claude-opus-4-1")!;
        Assert.Equal(["name", "in", "w5", "w1h", "read", "out", "long"], m.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(known.Name, m.GetProperty("name").GetString());
        Assert.Equal(known.Rates.In, m.GetProperty("in").GetDecimal());
        Assert.Equal(known.Rates.W5, m.GetProperty("w5").GetDecimal());
        Assert.Equal(known.Rates.W1h, m.GetProperty("w1h").GetDecimal());
        Assert.Equal(known.Rates.Read, m.GetProperty("read").GetDecimal());
        Assert.Equal(known.Rates.Out, m.GetProperty("out").GetDecimal());
        if (known.Long is null) Assert.Equal(JsonValueKind.Null, m.GetProperty("long").ValueKind);
        else Assert.Equal(known.Long.Out, m.GetProperty("long").GetProperty("out").GetDecimal());

        // ein Modell mit eigenen Sätzen für lange Prompts trägt „long“ als Objekt
        var withLong = ModelWeights.All.First(w => w.Long is not null);
        var rows = new StatsOverview(Recent, [], [new StatsOverviewUsage(0, null, "all", "main", withLong.Prefix, 0, 1, 1, 1, 1, 1, 1)], [], [], []);
        using var d2 = JsonDocument.Parse(HostMessages.CentralStats(rows, View()));
        var lm = d2.RootElement.GetProperty("weights").GetProperty("models").GetProperty(withLong.Prefix);
        Assert.Equal(["in", "w5", "w1h", "read", "out"], lm.GetProperty("long").EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(withLong.Long!.In, lm.GetProperty("long").GetProperty("in").GetDecimal());

        // ohne Zeilen keine Modelle
        using var none = JsonDocument.Parse(HostMessages.CentralStats(new StatsOverview(Recent, [], [], [], [], []), View()));
        Assert.Empty(none.RootElement.GetProperty("weights").GetProperty("models").EnumerateObject());
    }

    [Fact]
    public void CentralStats_failed_ohne_Uebersicht()
    {
        using var doc = JsonDocument.Parse(HostMessages.CentralStats(null, View(failed: true)));
        var root = doc.RootElement;
        Assert.True(root.GetProperty("failed").GetBoolean());
        Assert.Equal("2026-10-15", root.GetProperty("recentFrom").GetString());
        foreach (var name in new[] { "sessions", "usage", "context", "tools", "runs" })
            Assert.Equal(0, root.GetProperty(name).GetArrayLength());
        Assert.Empty(root.GetProperty("weights").GetProperty("models").EnumerateObject());
        Assert.Equal(2, root.GetProperty("catalog").GetArrayLength());   // der Katalog bleibt auch dann
        Assert.Throws<ArgumentNullException>(() => HostMessages.CentralStats(null, null!));
    }

    [Fact]
    public void CentralStatsReading_Form()
    {
        Assert.Equal("""{"type":"central-stats-reading","reading":{"done":2,"total":5,"percent":40,"paused":true},"firstPass":true}""",
            HostMessages.CentralStatsReading(new CentralReading(2, 5, 40, Paused: true), firstPass: true));
        Assert.Equal("""{"type":"central-stats-reading","reading":{"done":3,"total":3,"percent":100,"paused":false},"firstPass":false}""",
            HostMessages.CentralStatsReading(new CentralReading(5, 3, 140), firstPass: false));   // geklemmt wie bei central-reading
        Assert.Equal("""{"type":"central-stats-reading","reading":null,"firstPass":false}""", HostMessages.CentralStatsReading(null, false));
    }
}
