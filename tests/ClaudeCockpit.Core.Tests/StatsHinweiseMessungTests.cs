// StatsHinweiseMessungTests.cs – Messung der Statistik-Hinweise an den echten Protokollen
// Zweck: Läuft nur mit der Umgebungsvariablen COCKPIT_STATISTIK_HINWEISE=<projects> (sonst übersprungen, auch im Gate; Attribut
//        StatistikHinweiseFact). <projects> ist Claudes Ordner „projects“; liegen darin selbst Hauptprotokolle (*.jsonl), gilt sein
//        Elternordner (wie StatsLeistungTests). Zählt die Protokolle wie die Zentrale (StatsSweep, Fassung 2 mit attachment-Zeilen) in
//        eine neue stats.db unter ‹temp›\Cockpit Prüfung\statistik-hinweise\h-‹kennung›\… (am Ende gelöscht, auch bei Fehlschlag),
//        baut danach aus der Datei die Meldungen (StatsHintBuilder, gegen die echte Platte, nur lesend) und schreibt je Regel die
//        Zahl der Meldungen und der Projekte – nie Pfade, Namen oder Inhalte. Nie die echte stats.db, nie ein Schreiben in Claudes
//        Ordner.
// Aufruf: $env:COCKPIT_STATISTIK_HINWEISE = "$env:USERPROFILE\.claude\projects"; $env:COCKPIT_STATISTIK_HINWEISE_ARCHIV = 'F:\Archiv'
//        $env:COCKPIT_STATISTIK_HINWEISE_VERGLEICH = '146.2'
//        dotnet test tests\ClaudeCockpit.Core.Tests --filter "FullyQualifiedName~StatsHinweiseMessung" --logger "console;verbosity=detailed"
// Stand: 2026-12-02
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsHinweiseMessungTests(ITestOutputHelper output)
{
    public const string Variable = "COCKPIT_STATISTIK_HINWEISE";
    public const string CompareVariable = "COCKPIT_STATISTIK_HINWEISE_VERGLEICH";
    public const string ArchiveVariable = "COCKPIT_STATISTIK_HINWEISE_ARCHIV";

    private const int ThreadModeBackgroundBegin = 0x00010000;
    private const int ThreadModeBackgroundEnd = 0x00020000;
    private const int ThreadPriorityBelowNormal = -1;
    private const double Tolerance = 1.25;

    private static readonly string[] SixKinds =
        ["instructions", "skill_listing", "agent_listing_delta", "hook_additional_context", "nested_memory", "read_truncation_notice"];

    [StatistikHinweiseFact]
    public void Hinweise_an_den_echten_Protokollen_Dauer_Last_und_Zahlen_je_Regel()
    {
        var projectsDir = ProjectsDir();
        Assert.True(Directory.Exists(projectsDir), $"Ordner fehlt: {projectsDir}");
        double? compare = double.TryParse(Environment.GetEnvironmentVariable(CompareVariable)?.Trim().Replace(',', '.'), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var cv) && cv > 0 ? cv : null;
        var archive = Environment.GetEnvironmentVariable(ArchiveVariable) is { } a && !string.IsNullOrWhiteSpace(a)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(a.Trim()))
            : null;
        IReadOnlyList<string> archives = archive is null ? [] : [archive];

        var root = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "statistik-hinweise");
        var run = Path.Combine(root, "h-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(run);
        var resultFile = Path.Combine(root, $"h-ergebnis-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        var log = new StringBuilder();
        void Say(string line)
        {
            log.AppendLine(line);
            output.WriteLine(line);
            File.WriteAllText(resultFile, log.ToString());
        }

        try
        {
            Say($"Ergebnisdatei: {resultFile}");
            var dirs = StatsSweep.Order([], ArtifactCatalogSweep.Order(ArtifactCatalogSweep.Candidates(projectsDir, archives, [])));
            Say($"Quelle: {projectsDir} | Ablageort: {archive ?? "(keiner)"}");
            Say($"Rechner: {Environment.ProcessorCount} logische Kerne; Beginn {DateTime.Now:yyyy-MM-dd HH:mm:ss}; Projekte in der Reihenfolge des Durchgangs: {dirs.Count}");

            var free = StatsPaths.ForTesting(Path.Combine(run, "ungedrosselt"));
            var slow = StatsPaths.ForTesting(Path.Combine(run, "gedrosselt"));
            var r1 = Measure(free, projectsDir, dirs, archives, throttled: false);
            Report(Say, "(1) frisch, ohne Drossel", r1);
            var r2 = Measure(slow, projectsDir, dirs, archives, throttled: true);
            Report(Say, "(2) frisch, mit 0,5 Kern", r2);
            var r3 = Measure(slow, projectsDir, dirs, archives, throttled: true);
            Report(Say, "(3) zweiter Lauf, mit 0,5 Kern (nur Neues)", r3);

            Hints(Say, slow, projectsDir);
            VorfilterAndCatalog(Say, projectsDir);

            if (compare is { } baseline)
            {
                var limit = baseline * Tolerance;
                Say(string.Create(CultureInfo.InvariantCulture,
                    $"Vergleich: Lauf (2) {r2.Wall.TotalSeconds:F1} s gegen {baseline:F1} s ohne Hinweise (Grenze 1,25 ×: {limit:F1} s) → {(r2.Wall.TotalSeconds <= limit ? "innerhalb" : "ÜBER der Grenze")}"));
                Assert.True(r2.Wall.TotalSeconds <= limit, $"Lauf (2) {r2.Wall.TotalSeconds:F1} s über 1,25 × {baseline:F1} s");
            }
            else Say($"Vergleich: {CompareVariable} nicht gesetzt – Lauf (2) nur berichtet ({r2.Wall.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)} s)");
            Say($"Ende {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        }
        finally
        {
            try
            {
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(run)) Directory.Delete(run, recursive: true);
                Say($"Prüf-Datei gelöscht: {!Directory.Exists(run)}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Say($"Prüf-Datei NICHT gelöscht ({e.GetType().Name})");
            }
        }
    }

    /// <summary>Claudes Ordner „projects“ aus der Umgebungsvariablen (Kopf).</summary>
    private static string ProjectsDir()
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.GetEnvironmentVariable(Variable)!.Trim()));
        return Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.jsonl", SearchOption.TopDirectoryOnly).Any()
            ? Path.GetDirectoryName(dir)!
            : dir;
    }

    private static void Report(Action<string> say, string name, Result m)
    {
        if (m.Error is not null) say($"{name}: FEHLER {m.Error.GetType().Name}");
        Assert.Null(m.Error);
        var s = m.Summary!;
        var wall = Math.Max(m.Wall.TotalSeconds, 0.001);
        say($"{name}:");
        say(string.Create(CultureInfo.InvariantCulture,
            $"  Dauer (Wand): {m.Wall.TotalSeconds:F1} s | CPU des Threads: {m.ThreadCpu.TotalSeconds:F1} s | Kerne im Mittel: {m.ThreadCpu.TotalSeconds / wall:F2} (Ziel mit Drossel ≈ 0,5) | Hintergrundmodus {(m.Background ? "ja" : "NEIN")}"));
        say(string.Create(CultureInfo.InvariantCulture,
            $"  Gelesen: {s.Projects} Projekte, {s.Files} Dateien, {s.Bytes / 1e9:F2} GB, {s.NewRefs} neue Antworten, abgebrochen {s.Cancelled}"));
    }

    /// <summary>Meldungen aus der gezählten Datei (StatsHintBuilder, Platte nur lesend): je Regel Zahl und Projekte, nie Namen.</summary>
    private static void Hints(Action<string> say, string db, string projectsDir)
    {
        var claudeRoot = Path.GetDirectoryName(projectsDir) ?? projectsDir;
        var catalog = ClaudeModelCatalog.Load(claudeRoot);
        var watch = Stopwatch.StartNew();
        HintFacts facts;
        using (var store = StatsStore.Open(db, out _, out _))
            facts = store.HintFacts(CentralStats.RecentFrom(DateTimeOffset.Now, TimeZoneInfo.Local));
        var factsMs = watch.ElapsedMilliseconds;
        watch.Restart();
        var disk = new StatsHintDisk(() => false);
        disk.Begin();
        var report = StatsHintBuilder.Build(facts, disk, catalog, claudeRoot, TimeZoneInfo.Local);
        var buildMs = watch.ElapsedMilliseconds;
        Assert.NotNull(report);
        say(string.Create(CultureInfo.InvariantCulture,
            $"Hinweise: Fakten {factsMs} ms ({facts.Projects.Count} Projekte, {facts.Counts.Count} Zählungen, {facts.Stands.Count} Stände), Gegenprobe und Meldungen {buildMs} ms, {disk.Files} Dateien an der Platte gefragt; {report.Items.Count} Meldungen"));
        foreach (var rule in StatsHintRules.All)
        {
            var items = report.Items.Where(i => i.Rule == rule.Id).ToList();
            var also = report.Items.Where(i => i.Also is { } a && a.Rule == rule.Id).ToList();
            var projects = items.Select(i => i.Dir).Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var general = items.Count(i => i.Dir.Length == 0);
            var occurrences = items.Sum(i => i.Days?.Sum(d => d.Count) ?? 0);
            var facted = facts.Counts.Where(c => c.Rule == rule.Id).ToList();   // vor der Gegenprobe an der Platte
            say($"  {rule.Id} ({rule.Level}, {rule.Topic}): {items.Count} Meldungen in {projects} Projekten, {general} unter „Alle Projekte“, Vorkommen in den Tagen {occurrences}, davon aufgestiegen aus {rule.Id}: {also.Count} | in den Fakten vor der Gegenprobe: {facted.Count} Gegenstände, {facted.Sum(c => c.Days.Sum(d => d.Count))} Vorkommen");
        }
        say($"  Stufen: {report.Items.Count(i => i.Level == "warn")} Warnungen, {report.Items.Count(i => i.Level == "info")} Hinweise");
    }

    /// <summary>(a) Zeilen mit dem Anfang des Vorfilters, deren oberstes „type“ nicht „attachment“ ist (erwartet 0); (b) Fenster im Katalog.</summary>
    private static void VorfilterAndCatalog(Action<string> say, string projectsDir)
    {
        long files = 0, lines = 0, prefixed = 0, skipped = 0, wrongType = 0, unreadable = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var f in new DirectoryInfo(projectsDir).EnumerateFiles("*.jsonl", options))
        {
            files++;
            try
            {
                using var stream = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (reader.ReadLine() is { } line)
                {
                    lines++;
                    if (!HasPrefix(line, out var kind)) continue;
                    prefixed++;
                    if (Array.IndexOf(SixKinds, kind) < 0) skipped++;
                    if (TopType(line) is not "attachment") wrongType++;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unreadable++;
            }
        }
        say($"Vorfilter (P-7): {files} Dateien, {lines} Zeilen (ohne Inhalte); {prefixed} mit dem Anfang des Vorfilters, davon {skipped} mit einer Art außerhalb der sechs (würden übergangen); oberstes type nicht attachment: {wrongType} (erwartet 0); Dateien nicht lesbar: {unreadable}");
        Assert.Equal(0, wrongType);

        var catalog = ClaudeModelCatalog.Load(Path.GetDirectoryName(projectsDir) ?? projectsDir, out var failure);
        var withWindow = catalog.Count(m => m.Window is > 0);
        say($"Modellkatalog: {catalog.Count} Modelle, davon {withWindow} mit Fenster und {catalog.Count - withWindow} ohne; Fehler beim Laden: {(failure is null ? "keiner" : "ja")}");
    }

    /// <summary>Anfang {"parentUuid":(null|"…"),"isSidechain":(true|false),"attachment":{"type":"‹art›"; Art ohne Maskierung.</summary>
    private static bool HasPrefix(string json, out string kind)
    {
        kind = "";
        var s = json.AsSpan();
        var i = 0;
        if (!Eat(s, ref i, "{\"parentUuid\":")) return false;
        if (Eat(s, ref i, "null")) { }
        else if (i < s.Length && s[i] == '"')
        {
            i++;
            var end = s[i..].IndexOfAny('"', '\\');
            if (end < 0 || s[i + end] == '\\') return false;
            i += end + 1;
        }
        else return false;
        if (!Eat(s, ref i, ",\"isSidechain\":")) return false;
        if (!Eat(s, ref i, "true") && !Eat(s, ref i, "false")) return false;
        if (!Eat(s, ref i, ",\"attachment\":{\"type\":\"")) return false;
        var e = s[i..].IndexOfAny('"', '\\');
        if (e <= 0 || s[i + e] == '\\') return false;
        kind = s.Slice(i, e).ToString();
        return true;
    }

    private static bool Eat(ReadOnlySpan<char> s, ref int i, string literal)
    {
        if (!s[i..].StartsWith(literal, StringComparison.Ordinal)) return false;
        i += literal.Length;
        return true;
    }

    /// <summary>Oberstes „type“ der Zeile; null, wenn sie kein Objekt oder nicht lesbar ist (zählt dann als „nicht attachment“).</summary>
    private static string? TopType(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Result(CatalogSweepSummary? Summary, Exception? Error, bool Background, TimeSpan Wall, TimeSpan ThreadCpu);

    /// <summary>Ein Durchgang auf einem eigenen Thread im Hintergrundmodus von Windows (wie StatsLeistungTests), Store auf demselben Thread.</summary>
    private static Result Measure(string db, string projectsDir, IReadOnlyList<string> dirs, IReadOnlyList<string> archives, bool throttled)
    {
        Result? result = null;
        var thread = new Thread(() =>
        {
            var windows = OperatingSystem.IsWindows();
            var background = windows && SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundBegin);
            if (windows) SetThreadPriority(GetCurrentThread(), ThreadPriorityBelowNormal);
            CatalogSweepSummary? summary = null;
            Exception? error = null;
            var cpu0 = ThreadCpu();
            var wall = Stopwatch.StartNew();
            try
            {
                using var store = StatsStore.Open(db, out _, out _);
                var throttle = throttled ? new CatalogThrottle(CatalogThrottle.DefaultMaxCores, ThreadCpu, () => wall.Elapsed) : null;
                summary = StatsSweep.Run(store, projectsDir, () => dirs, archives, _ => { }, throttle,
                    (pause, token) => !token.WaitHandle.WaitOne(pause), CancellationToken.None);
            }
            catch (Exception e)
            {
                error = e;
            }
            finally
            {
                wall.Stop();
                if (background) SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundEnd);
            }
            var cpu = ThreadCpu() - cpu0;
            SqliteConnection.ClearAllPools();
            result = new Result(summary, error, background, wall.Elapsed, cpu);
        })
        { IsBackground = true, Name = "Statistik (Messung Hinweise)", Priority = ThreadPriority.BelowNormal };
        thread.Start();
        thread.Join();
        return result!;
    }

    private static TimeSpan ThreadCpu()
    {
        if (!OperatingSystem.IsWindows() || !GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user)) return TimeSpan.Zero;
        return TimeSpan.FromTicks(kernel + user);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadPriority(nint thread, int priority);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);
}

/// <summary>Übersprungen ohne <c>COCKPIT_STATISTIK_HINWEISE</c> (Muster StatistikLeistungFactAttribute).</summary>
public sealed class StatistikHinweiseFactAttribute : FactAttribute
{
    public StatistikHinweiseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(StatsHinweiseMessungTests.Variable)))
            Skip = $"Messung der Hinweise nur mit {StatsHinweiseMessungTests.Variable}=<projects> (Plan „Statistik-Hinweise“, Task 10).";
    }
}
