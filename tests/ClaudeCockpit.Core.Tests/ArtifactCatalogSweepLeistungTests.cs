// ArtifactCatalogSweepLeistungTests.cs – Nachlesen aller Projekte in ein neues
//                                         Artefakt-Verzeichnis, ungedrosselt und mit ½ Kern
// Zweck: Läuft nur mit der Umgebungsvariablen COCKPIT_ARTEFAKT_LEISTUNG=<projects>. <projects> ist Claudes Ordner „projects“; liegen
//        darin selbst Hauptprotokolle, gilt sein Elternordner. Optional COCKPIT_ARTEFAKT_LEISTUNG_ARCHIV=
//        <ablageort> (Rohkopien und gepackte Zeiträume des Agenten-Archivs; archive.db wird nie geöffnet).
// Aufruf: $env:COCKPIT_ARTEFAKT_LEISTUNG = "$env:USERPROFILE\.claude\projects"; $env:COCKPIT_ARTEFAKT_LEISTUNG_ARCHIV = 'F:\Archiv'
//        dotnet test tests\ClaudeCockpit.Core.Tests --filter "FullyQualifiedName~ArtifactCatalogSweepLeistung"
//        --logger "console;verbosity=detailed"
// Stand: 2026-11-23
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using ClaudeCockpit.Core.Artifacts;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactCatalogSweepLeistungTests(ITestOutputHelper output)
{
    public const string ArchiveVariable = "COCKPIT_ARTEFAKT_LEISTUNG_ARCHIV";

    private const int ThreadModeBackgroundBegin = 0x00010000;
    private const int ThreadModeBackgroundEnd = 0x00020000;
    private const int ThreadPriorityBelowNormal = -1;

    [ArtefaktLeistungFact]
    public void Alle_Projekte_ungedrosselt_und_mit_halbem_Kern()
    {
        var projectsDir = ProjectsDir();
        Assert.True(Directory.Exists(projectsDir), $"Ordner fehlt: {projectsDir}");
        var archive = Environment.GetEnvironmentVariable(ArchiveVariable) is { } a && !string.IsNullOrWhiteSpace(a)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(a.Trim()))
            : null;
        IReadOnlyList<string> archives = archive is null ? [] : [archive];

        var root = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "artefakt-leistung");
        var run = Path.Combine(root, "v3-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(run);
        var resultFile = Path.Combine(root, $"v3-ergebnis-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        var log = new StringBuilder();
        void Say(string line)
        {
            log.AppendLine(line);
            output.WriteLine(line);
            File.WriteAllText(resultFile, log.ToString());
        }

        try
        {
            var plan = Stopwatch.StartNew();
            var dirs = ArtifactCatalogSweep.Order(ArtifactCatalogSweep.Candidates(projectsDir, archives, []));
            plan.Stop();
            var (files, bytes) = Inventory(projectsDir);
            Say($"Quelle: {projectsDir} | Ablageort: {archive ?? "(keiner)"}");
            Say(string.Create(CultureInfo.InvariantCulture,
                $"Projekte (Candidates + Order): {dirs.Count} in {plan.Elapsed.TotalMilliseconds:F0} ms | *.jsonl unter projects (rekursiv): {files} Dateien, {bytes / 1e9:F2} GB"));
            Say($"Rechner: {Environment.ProcessorCount} logische Kerne; Beginn {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            var free = ArtifactCatalogPaths.ForTesting(Path.Combine(run, "ungedrosselt"));
            var slow = ArtifactCatalogPaths.ForTesting(Path.Combine(run, "gedrosselt"));
            Report(Say, "(1) frisch, ohne Drossel", Measure(free, projectsDir, dirs, archives, throttled: false, overview: false));
            Report(Say, "(2) frisch, mit 0,5 Kern", Measure(slow, projectsDir, dirs, archives, throttled: true, overview: true));
            Report(Say, "(3) zweiter Lauf, mit 0,5 Kern (nur Neues)", Measure(slow, projectsDir, dirs, archives, throttled: true, overview: false));

            SqliteConnection.ClearAllPools();
            Say(string.Create(CultureInfo.InvariantCulture,
                $"catalog.db nach (2)/(3): {Size(slow) / 1e6:F2} MB (samt -wal/-shm)"));
            Say($"Ende {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        }
        finally
        {
            try
            {
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(run)) Directory.Delete(run, recursive: true);
                Say($"Prüf-Verzeichnis gelöscht: {!Directory.Exists(run)} ({run})");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Say($"Prüf-Verzeichnis NICHT gelöscht ({e.GetType().Name}): {run}");
            }
        }
    }

    /// <summary>Claudes Ordner „projects“ aus der Umgebungsvariablen (Kopf).</summary>
    private static string ProjectsDir()
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.GetEnvironmentVariable(ArtifactCatalogScannerLeistungTests.Variable)!.Trim()));
        return Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.jsonl", SearchOption.TopDirectoryOnly).Any()
            ? Path.GetDirectoryName(dir)!
            : dir;
    }

    private static void Report(Action<string> say, string name, Result m)
    {
        if (m.Error is not null) say($"{name}: FEHLER {m.Error.GetType().Name}: {m.Error.Message}");
        Assert.Null(m.Error);
        var s = m.Summary!;
        var wall = Math.Max(m.Wall.TotalSeconds, 0.001);
        say($"{name}:");
        say($"  Hintergrundmodus: {(m.Background ? "ja (BEGIN, dann BELOW_NORMAL)" : "NEIN – BEGIN abgelehnt")}");
        say(string.Create(CultureInfo.InvariantCulture,
            $"  Dauer (Wand): {m.Wall.TotalSeconds:F1} s | CPU des Threads: {m.ThreadCpu.TotalSeconds:F1} s | CPU des Prozesses: {m.ProcessCpu.TotalSeconds:F1} s"));
        say(string.Create(CultureInfo.InvariantCulture,
            $"  Kerne im Mittel: Thread {m.ThreadCpu.TotalSeconds / wall:F2}, Prozess {m.ProcessCpu.TotalSeconds / wall:F2} (Ziel mit Drossel ≈ 0,5)"));
        say(string.Create(CultureInfo.InvariantCulture,
            $"  Pausen: {m.Pauses} mit zusammen {s.Paused.TotalSeconds:F1} s (längste {m.LongestPause.TotalMilliseconds:F0} ms)"));
        say(string.Create(CultureInfo.InvariantCulture,
            $"  Gelesen: {s.Projects} Projekte, {s.Files} Dateien, {s.Bytes / 1e9:F2} GB ({s.Bytes / 1e6 / wall:F0} MB/s), {s.NewRefs} neue Bezüge, abgebrochen {s.Cancelled}"));
        say(string.Create(CultureInfo.InvariantCulture,
            $"  Fortschritt: {m.ProgressCalls} Meldungen, längste Lücke {m.LongestGap.TotalSeconds:F1} s, letzter Anteil {m.LastPercent} %"));
        if (m.OverviewTime is { } t)
            say(string.Create(CultureInfo.InvariantCulture,
                $"  Übersicht (Overview 1000 × 20): {t.TotalMilliseconds:F0} ms, {m.OverviewEntries} Einträge, abgeschnitten {m.OverviewTruncated}"));
    }

    /// <summary>Zahl und Bytes der *.jsonl unter dem Ordner (nur Verzeichniseinträge, keine Inhalte).</summary>
    private static (int Files, long Bytes) Inventory(string dir)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var files = 0;
        long bytes = 0;
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.jsonl", options))
        {
            files++;
            bytes += f.Length;
        }
        return (files, bytes);
    }

    private sealed record Result(CatalogSweepSummary? Summary, Exception? Error, bool Background, TimeSpan Wall, TimeSpan ThreadCpu,
        TimeSpan ProcessCpu, int Pauses, TimeSpan LongestPause, int ProgressCalls, TimeSpan LongestGap, int LastPercent,
        TimeSpan? OverviewTime, int OverviewEntries, bool OverviewTruncated);

    /// <summary>Ein Durchgang auf einem eigenen Thread im Hintergrundmodus von Windows (Kopf), Store auf demselben Thread.</summary>
    private static Result Measure(string db, string projectsDir, IReadOnlyList<string> dirs, IReadOnlyList<string> archives,
        bool throttled, bool overview)
    {
        Result? result = null;
        var thread = new Thread(() =>
        {
            var windows = OperatingSystem.IsWindows();
            var background = windows && SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundBegin);
            if (windows) SetThreadPriority(GetCurrentThread(), ThreadPriorityBelowNormal);
            CatalogSweepSummary? summary = null;
            Exception? error = null;
            var calls = 0;
            var gap = TimeSpan.Zero;
            var last = TimeSpan.Zero;
            var lastPercent = 0;
            var pauses = 0;
            var longestPause = TimeSpan.Zero;
            TimeSpan? overviewTime = null;
            var overviewEntries = 0;
            var overviewTruncated = false;
            var cpu0 = ThreadCpu();
            var process0 = ProcessCpu();
            TimeSpan? cpu1 = null;
            var process1 = TimeSpan.Zero;
            var wall = Stopwatch.StartNew();
            void Stop()
            {
                if (cpu1 is not null) return;
                wall.Stop();
                cpu1 = ThreadCpu();
                process1 = ProcessCpu();
            }
            try
            {
                using var store = ArtifactCatalogStore.Open(db, out _);
                var throttle = throttled ? new CatalogThrottle(CatalogThrottle.DefaultMaxCores, ThreadCpu, () => wall.Elapsed) : null;
                summary = ArtifactCatalogSweep.Run(store, projectsDir, dirs, archives, p =>
                {
                    var now = wall.Elapsed;
                    if (calls > 0 && now - last > gap) gap = now - last;
                    last = now;
                    calls++;
                    lastPercent = p.Percent;
                }, throttle, (pause, token) =>
                {
                    pauses++;
                    if (pause > longestPause) longestPause = pause;
                    return !token.WaitHandle.WaitOne(pause);
                }, CancellationToken.None);
                Stop();   // Wand und CPU nur bis zum Ende des Durchgangs (ohne die Übersicht)
                if (overview)
                {
                    var watch = Stopwatch.StartNew();
                    var o = store.Overview(1000, 20);
                    overviewTime = watch.Elapsed;
                    overviewEntries = o.Entries.Count;
                    overviewTruncated = o.Truncated;
                }
            }
            catch (Exception e)
            {
                error = e;
            }
            finally
            {
                Stop();
                if (background) SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundEnd);
            }
            result = new Result(summary, error, background, wall.Elapsed, cpu1!.Value - cpu0, process1 - process0, pauses, longestPause,
                calls, gap, lastPercent, overviewTime, overviewEntries, overviewTruncated);
        })
        { IsBackground = true, Name = "Artefakt-Verzeichnis (Messung V3)", Priority = ThreadPriority.BelowNormal };
        thread.Start();
        thread.Join();
        return result!;
    }

    /// <summary>Kern- plus Benutzerzeit des aufrufenden Threads (GetThreadTimes); ohne Windows 0.</summary>
    private static TimeSpan ThreadCpu()
    {
        if (!OperatingSystem.IsWindows() || !GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user)) return TimeSpan.Zero;
        return TimeSpan.FromTicks(kernel + user);
    }

    private static TimeSpan ProcessCpu()
    {
        using var process = Process.GetCurrentProcess();
        return process.TotalProcessorTime;
    }

    private static long Size(string db) =>
        new[] { db, db + "-wal", db + "-shm" }.Where(File.Exists).Sum(p => new FileInfo(p).Length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadPriority(nint thread, int priority);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);
}
