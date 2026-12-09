// StatsQueryLeistungTests.cs – Messung der Abfragen der Statistik für Claude (MCP) bei 200 000 Antworten
// Zweck: Läuft nur mit der Umgebungsvariablen COCKPIT_STATISTIK_MCP_LEISTUNG=1 (sonst übersprungen, auch im Gate; Muster
//        StatistikLeistungFactAttribute). Legt unter ‹temp›\Cockpit Prüfung\statistik-mcp-leistung\‹kennung›\stats.db künstlich
//        200 000 Antworten an (StatsTestData.Many: 2 000 Sitzungen in 40 Projekten, 60 Tage, drei Modelle, eins unbekannt), misst
//        je Abfrage den ersten Aufruf und den Median von fünf weiteren – jeder Aufruf mit eigener Verbindung über StatsReader.Read
//        wie der Server – und löscht den Ordner am Ende (auch bei Fehlschlag). Ziel: Ranking(Projects) und Series(day, model) je
//        unter 1 s (Median). Nie die echte stats.db.
// Aufruf: $env:COCKPIT_STATISTIK_MCP_LEISTUNG = '1'
//        dotnet test tests\ClaudeCockpit.Core.Tests --filter "FullyQualifiedName~StatsQueryLeistung" --logger "console;verbosity=detailed"
// Stand: 2026-12-02
using System.Diagnostics;
using System.Globalization;
using System.Text;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsQueryLeistungTests(ITestOutputHelper output)
{
    public const string Variable = "COCKPIT_STATISTIK_MCP_LEISTUNG";

    [StatistikMcpLeistungFact]
    public void Abfragen_bei_200000_Antworten_unter_einer_Sekunde()
    {
        var root = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "statistik-mcp-leistung");
        var run = Path.Combine(root, Guid.NewGuid().ToString("N")[..8]);
        var resultFile = Path.Combine(root, $"ergebnis-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        Directory.CreateDirectory(run);
        var log = new StringBuilder();
        void Say(string line)
        {
            log.AppendLine(line);
            output.WriteLine(line);
            File.WriteAllText(resultFile, log.ToString());
        }

        try
        {
            var today = new DateOnly(2026, 11, 20);
            var recentFrom = today.AddDays(-CentralStats.RecentDays);
            var path = StatsPaths.ForTesting(run);
            var build = Stopwatch.StartNew();
            StatsTestData.Many(path, today, sessions: 2000, answersPerSession: 100, projects: 40, days: 60);
            build.Stop();
            Say($"Aufbau: 200 000 Antworten in {build.ElapsedMilliseconds} ms; Datei {new FileInfo(path).Length / 1024} KiB");

            var none = new StatsFilter(null, null, null, null, null, StatsWho.All);
            var all = new StatsRange(today.AddDays(-59), today, "alle Daten", true);
            var d30 = new StatsRange(today.AddDays(-29), today, "letzte 30 Tage", false);
            var p0 = none with { Folder = StatsFilter.FolderKey(@"C:\viel\p0") };
            var cases = new (string Name, Func<SqliteConnection, SqliteTransaction, object> Read, bool Goal)[]
            {
                ("Ranking(projects, all)", (c, t) => StatsQuery.Ranking(c, t, all, none, StatsTestData.Catalog, recentFrom, StatsArea.Projects, "share", 20), true),
                ("Ranking(projects, 30d)", (c, t) => StatsQuery.Ranking(c, t, d30, none, StatsTestData.Catalog, recentFrom, StatsArea.Projects, "share", 20), true),
                ("Series(all, day, model)", (c, t) => StatsQuery.Series(c, t, all, none, StatsTestData.Catalog, recentFrom, "day", "model"), true),
                ("Series(30d, day, model)", (c, t) => StatsQuery.Series(c, t, d30, none, StatsTestData.Catalog, recentFrom, "day", "model"), true),
                ("Summary(all)", (c, t) => StatsQuery.Summary(c, t, all, none, StatsTestData.Catalog, recentFrom), false),
                ("Summary(all, Projekt p0)", (c, t) => StatsQuery.Summary(c, t, all, p0, StatsTestData.Catalog, recentFrom), false),
                ("Ranking(sessions, all)", (c, t) => StatsQuery.Ranking(c, t, all, none, StatsTestData.Catalog, recentFrom, StatsArea.Sessions, "share", 100), false),
                ("Ranking(tools, all)", (c, t) => StatsQuery.Ranking(c, t, all, none, StatsTestData.Catalog, recentFrom, StatsArea.Tools, "share", 20), false),
                ("Known", (c, t) => StatsQuery.Known(c, t), false),
            };
            var slow = new List<string>();
            foreach (var (name, read, goal) in cases)
            {
                var times = new List<double>();
                for (var i = 0; i < 6; i++)
                {
                    var sw = Stopwatch.StartNew();
                    var result = StatsReader.Read(path, read, out var problem, out _);
                    sw.Stop();
                    Assert.Null(problem);
                    Assert.NotNull(result);
                    times.Add(sw.Elapsed.TotalMilliseconds);
                }
                var warm = times.Skip(1).Order().ToList();
                var median = warm[warm.Count / 2];
                Say(string.Create(CultureInfo.InvariantCulture,
                    $"{name}: erster Aufruf {times[0]:0} ms, Median {median:0} ms (min {warm[0]:0}, max {warm[^1]:0})"));
                if (goal && median >= 1000) slow.Add(name);
            }
            Assert.Empty(slow);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(run, true);
            }
            catch (IOException)
            {
            }
        }
    }
}

/// <summary>Übersprungen ohne <c>COCKPIT_STATISTIK_MCP_LEISTUNG</c> (Muster StatistikLeistungFactAttribute).</summary>
public sealed class StatistikMcpLeistungFactAttribute : FactAttribute
{
    public StatistikMcpLeistungFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(StatsQueryLeistungTests.Variable)))
            Skip = $"Messung nur mit {StatsQueryLeistungTests.Variable}=1 (Plan „Statistik für Claude (MCP)“, Task 3).";
    }
}
