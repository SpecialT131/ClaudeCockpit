// ArtifactCatalogScannerLeistungTests.cs – erstes Lesen eines ganzen Projekts in ein neues
//                                          Artefakt-Verzeichnis
// Zweck: Läuft nur mit der Umgebungsvariablen COCKPIT_ARTEFAKT_LEISTUNG=<ordner> (sonst übersprungen, auch im Gate; Muster
//        ArchiveIndexLeistungTests). <ordner> hat die Form von Claudes Ordner „projects“ (auch ‹ablageort›\sessions des Archivs:
//        dieselbe Form, Rohkopien); das Projekt nennt COCKPIT_ARTEFAKT_LEISTUNG_PROJEKT (Standard F--Meine-Projekte-Mein-Projekt).
//        Liegen in <ordner> selbst Hauptprotokolle (*.jsonl), ist <ordner> das Projekt und sein Elternordner „projects“.
// Aufruf: $env:COCKPIT_ARTEFAKT_LEISTUNG = '<ordner>'; dotnet test tests\ClaudeCockpit.Core.Tests
//        --filter "FullyQualifiedName~ArtifactCatalogScannerLeistung" --logger "console;verbosity=detailed"
// Stand: 2026-12-09
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using ClaudeCockpit.Core.Artifacts;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactCatalogScannerLeistungTests(ITestOutputHelper output)
{
    public const string Variable = "COCKPIT_ARTEFAKT_LEISTUNG";
    public const string ProjectVariable = "COCKPIT_ARTEFAKT_LEISTUNG_PROJEKT";
    private const string DefaultProject = "F--Meine-Projekte-Mein-Projekt";

    private const int ThreadModeBackgroundBegin = 0x00010000;
    private const int ThreadModeBackgroundEnd = 0x00020000;
    private const int ThreadPriorityBelowNormal = -1;

    [ArtefaktLeistungFact]
    public void Erstes_Lesen_eines_Projekts_im_Hintergrundmodus()
    {
        var (projectsDir, project) = Source();
        var projectDir = Path.Combine(projectsDir, project);
        Assert.True(Directory.Exists(projectDir), $"Projektordner fehlt: {projectDir}");

        var root = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "artefakt-leistung");
        var run = Path.Combine(root, "lauf-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(run);
        var resultFile = Path.Combine(root, $"ergebnis-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        var log = new StringBuilder();
        void Say(string line)
        {
            log.AppendLine(line);
            output.WriteLine(line);
            File.WriteAllText(resultFile, log.ToString());
        }

        try
        {
            var (files, bytes) = Inventory(projectDir);
            Say($"Quelle: {projectsDir} | Projekt {project} | *.jsonl im Ordner (rekursiv): {files} Dateien, {bytes / 1e9:F2} GB");
            Say($"Rechner: {Environment.ProcessorCount} logische Kerne; Beginn {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            var db = ArtifactCatalogPaths.ForTesting(run);
            var measured = Measure(db, projectsDir, project);
            if (measured.Error is not null) Say($"FEHLER im Lauf: {measured.Error.GetType().Name}: {measured.Error.Message}");
            Assert.Null(measured.Error);
            var s = measured.Summary!;
            var wall = measured.Wall.TotalSeconds;
            Say($"Hintergrundmodus: {(measured.Background ? "ja (BEGIN, dann BELOW_NORMAL)" : "NEIN – BEGIN abgelehnt")}");
            Say(string.Create(CultureInfo.InvariantCulture,
                $"Dauer (Wand): {wall:F1} s | CPU des Threads: {measured.ThreadCpu.TotalSeconds:F1} s (Kern {measured.ThreadKernel.TotalSeconds:F1} s, Benutzer {measured.ThreadUser.TotalSeconds:F1} s) | CPU des Prozesses: {measured.ProcessCpu.TotalSeconds:F1} s"));
            Say(string.Create(CultureInfo.InvariantCulture,
                $"Kerne im Mittel: Thread {measured.ThreadCpu.TotalSeconds / Math.Max(wall, 0.001):F2}, Prozess {measured.ProcessCpu.TotalSeconds / Math.Max(wall, 0.001):F2} (Grenze des Entwurfs ≈ 1)"));
            Say(string.Create(CultureInfo.InvariantCulture,
                $"Gelesen: {s.Files} Dateien, {s.Bytes / 1e9:F2} GB ({s.Bytes / 1e6 / Math.Max(wall, 0.001):F0} MB/s), {s.NewRefs} neue Bezüge, abgebrochen {s.Cancelled}"));
            Say(string.Create(CultureInfo.InvariantCulture,
                $"Fortschritt: {measured.ProgressCalls} Meldungen, erste nach {measured.FirstProgress.TotalMilliseconds:F0} ms, längste Lücke {measured.LongestGap.TotalSeconds:F1} s, zu lesen laut erster Meldung {measured.TotalBytes / 1e9:F2} GB"));
            Say($"Einträge in „Ganzes Projekt“ (Project, höchstens 5000): {measured.Entries}");

            SqliteConnection.ClearAllPools();
            var dbBytes = Size(db);
            var check = QuickCheck(db);
            var open = Stopwatch.StartNew();
            using (ArtifactCatalogStore.Open(db, out var reason))
            {
                open.Stop();
                Say(string.Create(CultureInfo.InvariantCulture,
                    $"catalog.db: {dbBytes / 1e6:F2} MB (nach dem Schließen, samt -wal/-shm) | PRAGMA quick_check(1): {check.Elapsed.TotalMilliseconds:F0} ms, Ergebnis „{check.Result}“ | ArtifactCatalogStore.Open: {open.Elapsed.TotalMilliseconds:F0} ms (neu angelegt: {reason ?? "nein"})"));
            }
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

    /// <summary>Quelle und Projekt aus den Umgebungsvariablen (Kopf).</summary>
    private static (string ProjectsDir, string Project) Source()
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.GetEnvironmentVariable(Variable)!.Trim()));
        if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.jsonl", SearchOption.TopDirectoryOnly).Any())
            return (Path.GetDirectoryName(dir)!, Path.GetFileName(dir));
        var project = Environment.GetEnvironmentVariable(ProjectVariable);
        return (dir, string.IsNullOrWhiteSpace(project) ? DefaultProject : project.Trim());
    }

    /// <summary>Zahl und Bytes der *.jsonl unter dem Projekt (nur Verzeichniseinträge, keine Inhalte).</summary>
    private static (int Files, long Bytes) Inventory(string projectDir)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var files = 0;
        long bytes = 0;
        foreach (var f in new DirectoryInfo(projectDir).EnumerateFiles("*.jsonl", options))
        {
            files++;
            bytes += f.Length;
        }
        return (files, bytes);
    }

    private sealed record Result(CatalogScanSummary? Summary, Exception? Error, bool Background, TimeSpan Wall, TimeSpan ThreadCpu,
        TimeSpan ThreadKernel, TimeSpan ThreadUser, TimeSpan ProcessCpu, int ProgressCalls, TimeSpan FirstProgress, TimeSpan LongestGap,
        long TotalBytes, int Entries);

    /// <summary>Ein Lauf auf einem eigenen Thread im Hintergrundmodus von Windows (Kopf), Store auf demselben Thread.</summary>
    private static Result Measure(string db, string projectsDir, string project)
    {
        Result? result = null;
        var thread = new Thread(() =>
        {
            var windows = OperatingSystem.IsWindows();
            var background = windows && SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundBegin);
            if (windows) SetThreadPriority(GetCurrentThread(), ThreadPriorityBelowNormal);
            CatalogScanSummary? summary = null;
            Exception? error = null;
            var calls = 0;
            var first = TimeSpan.Zero;
            var gap = TimeSpan.Zero;
            var last = TimeSpan.Zero;
            long total = 0;
            var entries = 0;
            var (kernel0, user0) = ThreadTimes();
            var process0 = ProcessCpu();
            (long Kernel, long User)? times = null;
            var process1 = TimeSpan.Zero;
            var wall = Stopwatch.StartNew();
            void Stop()
            {
                if (times is not null) return;
                wall.Stop();
                times = ThreadTimes();
                process1 = ProcessCpu();
            }
            try
            {
                using var store = ArtifactCatalogStore.Open(db, out _);
                summary = ArtifactCatalogScanner.ScanProject(store, projectsDir, project, [], p =>
                {
                    var now = wall.Elapsed;
                    if (calls == 0)
                    {
                        first = now;
                        total = p.BytesTotal;
                    }
                    else if (now - last > gap)
                    {
                        gap = now - last;
                    }
                    last = now;
                    calls++;
                }, CancellationToken.None);
                Stop();   // Wand und CPU nur bis zum Ende des Laufs (ohne die Abfrage der Einträge)
                entries = store.Project(project).Count;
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
            var (kernel1, user1) = times!.Value;
            var k = TimeSpan.FromTicks(kernel1 - kernel0);
            var u = TimeSpan.FromTicks(user1 - user0);
            result = new Result(summary, error, background, wall.Elapsed, k + u, k, u, process1 - process0, calls, first, gap, total, entries);
        })
        { IsBackground = true, Name = "Artefakt-Verzeichnis (Messung V2)", Priority = ThreadPriority.BelowNormal };
        thread.Start();
        thread.Join();
        return result!;
    }

    /// <summary>Kern- und Benutzerzeit des aufrufenden Threads in Ticks (100 ns); ohne Windows 0.</summary>
    private static (long Kernel, long User) ThreadTimes()
    {
        if (!OperatingSystem.IsWindows() || !GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user)) return (0, 0);
        return (kernel, user);
    }

    private static TimeSpan ProcessCpu()
    {
        using var process = Process.GetCurrentProcess();
        return process.TotalProcessorTime;
    }

    private static long Size(string db) =>
        new[] { db, db + "-wal", db + "-shm" }.Where(File.Exists).Sum(p => new FileInfo(p).Length);

    /// <summary>PRAGMA quick_check(1) auf einer eigenen Verbindung nur lesend (Dauer ohne Öffnen).</summary>
    private static (TimeSpan Elapsed, string Result) QuickCheck(string db)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA quick_check(1);";
        var watch = Stopwatch.StartNew();
        var value = Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "";
        return (watch.Elapsed, value);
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

public sealed class ArtefaktLeistungFactAttribute : FactAttribute
{
    public ArtefaktLeistungFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ArtifactCatalogScannerLeistungTests.Variable)))
            Skip = $"Messungen V2 und V3 nur mit {ArtifactCatalogScannerLeistungTests.Variable}=<ordner> (Plan „Artefakte Stufe C“, Task 8; Plan „Zentrale 7c-1“, Task 2).";
    }
}
